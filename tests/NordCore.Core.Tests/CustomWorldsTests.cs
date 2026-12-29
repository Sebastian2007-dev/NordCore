using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class CustomWorldsTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private static byte[] Field(string type, byte[] data) => [.. Encoding.ASCII.GetBytes(type), .. BitConverter.GetBytes((ushort)data.Length), .. data];

    private static byte[] Group(string kind, params (uint Id, string Name)[] records)
    {
        var data = records.SelectMany(record => Field("EDID", [.. Encoding.ASCII.GetBytes(record.Name), 0]) is var name
            ? (byte[])[.. Encoding.ASCII.GetBytes(kind), .. BitConverter.GetBytes(name.Length), .. new byte[4], .. BitConverter.GetBytes(record.Id), .. new byte[4], 44, 0, 0, 0, .. name] : []).ToArray();
        return [.. "GRUP"u8, .. BitConverter.GetBytes(24 + data.Length), .. Encoding.ASCII.GetBytes(kind), .. new byte[12], .. data];
    }

    private GameRecords Game()
    {
        var file = Path.Combine(_temp, GameRecords.FileName);
        File.WriteAllBytes(file, [.. Plugin(true), .. Group("LTEX", (0x101, "LFieldGrass01"), (0x102, "LRocks01"), (0x103, "LCoastBeach01"), (0x104, "LSnow01"), (0x105, "LDirtPath01")),
            .. Group("TREE", (0x201, "TreePineForest01"), (0x202, "TreePineForest02")), .. Group("STAT", (0x301, "Rock")), .. Group("KYWD", (0x302, "Keyword")), .. Group("NPC_", (0x501, "EncDeer")),
            .. Group("WATR", (0x18, "DefaultWater")), .. Group("CLMT", (0x812, "SkyrimClimate")), .. Group("MUSC", (0x401, "MUSExploreForestPine"))]);
        return new GameRecords(file);
    }

    private static byte[] Png(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static byte[] Gray(int width, int height, Func<int, int, byte> level) => Png(BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null,
        Enumerable.Range(0, width * height).Select(at => level(at % width, at / width)).ToArray(), width));

    private static byte[] Fine(int width, int height, Func<int, int, ushort> level) => Png(BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray16, null,
        Enumerable.Range(0, width * height).Select(at => level(at % width, at / width)).ToArray(), width * 2));

    private static byte[] Colors(int width, int height, Func<int, int, uint> color) => Png(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null,
        Enumerable.Range(0, width * height).Select(at => color(at % width, at / width)).ToArray(), width * 4));

    private byte[] Build(string worlds, params (string Name, byte[] Data)[] assets) => BuildAll(worlds, assets).Plugin;

    private (byte[] Plugin, Dictionary<string, byte[]> Files) BuildAll(string worlds, params (string Name, byte[] Data)[] assets)
    {
        var folder = Path.Combine(_temp, "mod");
        foreach (var (name, data) in assets)
        {
            var file = Path.Combine(folder, SkMod.AssetsOf("demo"), name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, data);
        }

        var game = Game();
        var looks = new ItemLooks("demo", folder, game, new GameArchives(""));
        return (CustomItems.Build(null, game, looks, Text(worlds)), looks.Files);
    }

    private sealed record Entry(string Kind, uint Id, uint Flags, Dictionary<string, List<byte[]>> Fields, string Groups);

    /// <summary>Liest das Plugin unabhängig vom Schreiber und prüft dabei Längen, Zählung und Verschachtelung.</summary>
    private static List<Entry> ReadBuilt(byte[] plugin)
    {
        uint Number(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(plugin.AsSpan(offset));
        var entries = new List<Entry>();
        var count = 0;
        void Walk(int offset, int end, string groups)
        {
            while (offset < end)
            {
                var (kind, size) = (Encoding.ASCII.GetString(plugin, offset, 4), (int)Number(offset + 4));
                count++;
                if (kind == "GRUP")
                {
                    Walk(offset + 24, offset + size, $"{groups}/{Number(offset + 12)}");
                    offset += size;
                    continue;
                }

                var data = plugin[(offset + 24)..(offset + 24 + size)];
                var flags = Number(offset + 8);
                if ((flags & 0x40000) != 0)
                {
                    using var unpacked = new MemoryStream();
                    new ZLibStream(new MemoryStream(data, 4, data.Length - 4), CompressionMode.Decompress).CopyTo(unpacked);
                    Assert.Equal(BitConverter.ToInt32(data), unpacked.Length);
                    data = unpacked.ToArray();
                }

                var fields = new GameRecord(kind, 0, 44, "", data).Fields().GroupBy(field => field.Type).ToDictionary(group => group.Key, group => group.Select(field => field.Data).ToList());
                entries.Add(new Entry(kind, Number(offset + 12), flags, fields, groups));
                offset += 24 + size;
            }

            Assert.Equal(end, offset);
        }

        var start = 24 + (int)Number(4);
        Assert.Equal(0u, Number(8));
        Walk(start, plugin.Length, "");
        Assert.Equal(count, (int)Number(24 + 6 + 4));
        Assert.Equal(entries.Count, entries.Select(entry => entry.Id).Distinct().Count());
        // Nur das Verzeichnis der Wege gehört zu Skyrim.
        Assert.All(entries, entry => Assert.Equal(entry.Kind == "NAVI" ? 0x12FB4 : 1u << 24, entry.Kind == "NAVI" ? entry.Id : entry.Id & 0xFF00_0000));
        return entries;
    }

    private static float Real(byte[] data, int index) => BitConverter.ToSingle(data, index * 4);

    /// <summary>Die Höhen einer Zelle in Einheiten, so wie Skyrim sie ausrechnet.</summary>
    private static float[,] Heights(Entry land)
    {
        var data = land.Fields["VHGT"][0];
        var result = new float[33, 33];
        var row = BitConverter.ToSingle(data) * 8;
        for (var y = 0; y < 33; y++)
        {
            row += (sbyte)data[4 + y * 33] * 8;
            var height = row;
            for (var x = 0; x < 33; x++)
            {
                height += x > 0 ? (sbyte)data[4 + y * 33 + x] * 8 : 0;
                result[x, y] = height;
            }
        }

        return result;
    }

    private static Dictionary<(int X, int Y), (Entry Cell, Entry Land, List<Entry> Things)> Cells(List<Entry> entries)
    {
        var cells = new Dictionary<(int, int), (Entry, Entry, List<Entry>)>();
        foreach (var (index, cell) in entries.Index().Where(entry => entry.Item is { Kind: "CELL", Flags: 0 }))
        {
            Assert.Equal("LAND", entries[index + 1].Kind);
            cells.Add((BitConverter.ToInt32(cell.Fields["XCLC"][0]), BitConverter.ToInt32(cell.Fields["XCLC"][0], 4)),
                (cell, entries[index + 1], entries.Skip(index + 2).SkipWhile(entry => entry.Kind == "NAVM").TakeWhile(entry => entry.Kind is "REFR" or "ACHR").ToList()));
        }

        return cells;
    }

    [Fact]
    public void Aus_dem_Bild_wird_zusammenhaengendes_Land()
    {
        // 97 Punkte sind genau drei Zellen. Nach Osten steigt es an, oben im Bild liegt eine hohe Kante.
        var entries = ReadBuilt(Build("""[ { "id": "Isle", "name": "Insel", "map": "a.png", "height": 8000, "water": 25.5 } ]""", ("a.png", Fine(97, 97, (x, y) => (ushort)(y == 0 ? 65535 : x * 200)))));
        var world = entries.Single(entry => entry.Kind == "WRLD");
        Assert.Equal("Insel\0", Encoding.UTF8.GetString(world.Fields["FULL"][0]));
        Assert.Equal(800, Real(world.Fields["DNAM"][0], 1), 0.1);
        Assert.Equal((-4096f, -4096f, 8192f, 8192f), (Real(world.Fields["NAM0"][0], 0), Real(world.Fields["NAM0"][0], 1), Real(world.Fields["NAM9"][0], 0), Real(world.Fields["NAM9"][0], 1)));
        var cells = Cells(entries);
        Assert.Equal(9, cells.Count);
        var heights = cells.ToDictionary(cell => cell.Key, cell => Heights(cell.Value.Land));
        foreach (var ((x, y), own) in heights)
        {
            Assert.Equal("/0/1/4/5", cells[(x, y)].Cell.Groups);
            Assert.Equal("/0/1/4/5/6/9", cells[(x, y)].Land.Groups);
            for (var i = 0; i < 33; i++)
            {
                Assert.Equal(own[32, i], heights.TryGetValue((x + 1, y), out var east) ? east[0, i] : own[32, i]);
                Assert.Equal(own[i, 32], heights.TryGetValue((x, y + 1), out var north) ? north[i, 0] : own[i, 32]);
            }
        }

        Assert.Equal(0, heights[(-1, -1)][0, 0]);
        Assert.Equal(96 * 200 / 65535.0 * 8000, heights[(1, -1)][32, 0], 8.0);
        // Die Kante im Norden ist auf das begrenzt, was Skyrim speichern kann.
        Assert.Equal(heights[(-1, 1)][0, 31] + 120 * 8, heights[(-1, 1)][0, 32]);
        var normal = cells[(0, 0)].Land.Fields["VNML"][0];
        Assert.True((sbyte)normal[0] < 0 && normal[1] == 0 && normal[2] > 100);
    }

    [Fact]
    public void Boden_richtet_sich_nach_Hang_Wasser_und_gemalten_Farben()
    {
        // Links tief, rechts hoch, dazwischen eine Wand. Unten ist ein Weg gemalt, halb so groß wie die Karte.
        var entries = ReadBuilt(Build("""
            [ { "id": "Isle", "name": "Insel", "map": "a.png", "height": 4000, "water": 50, "snow": 200, "paint": { "image": "b.png", "colors": { "#FF0000": "LDirtPath01" } } } ]
            """, ("a.png", Fine(33, 33, (x, _) => (ushort)(x < 14 ? 10_000 : x > 18 ? 65535 : 10_000 + (x - 13) * 9000))), ("b.png", Colors(16, 16, (_, y) => y == 15 ? 0xFFFA0505u : 0xFFFFFFFFu))));
        var land = Cells(entries)[(0, 0)].Land;
        Assert.Equal(4, land.Fields["BTXT"].Count);
        var cover = new Dictionary<(uint Ground, int X, int Y), float>();
        foreach (var (head, points) in land.Fields["ATXT"].Zip(land.Fields["VTXT"]))
        {
            for (var at = 0; at < points.Length; at += 8)
            {
                var place = BitConverter.ToUInt16(points, at);
                cover[(BitConverter.ToUInt32(head), head[4] % 2 * 16 + place % 17, head[4] / 2 * 16 + place / 17)] = BitConverter.ToSingle(points, at + 4);
            }
        }

        Assert.Equal(1, cover[(0x103, 3, 20)]);
        Assert.Equal(1, cover[(0x104, 30, 20)]);
        Assert.Equal(1, cover[(0x102, 16, 20)]);
        Assert.DoesNotContain((0x102u, 30, 20), cover.Keys);
        Assert.Equal((1f, false), (cover[(0x105, 20, 0)], cover.ContainsKey((0x105, 20, 10))));
    }

    [Fact]
    public void Pflanzen_und_Objekte_stehen_auf_dem_Boden()
    {
        const string json = """
            [ { "id": "Isle", "name": "Insel", "map": "a.png", "height": 2550, "water": 50, "start": [10, 20],
                "plants": [ { "what": ["TreePineForest01", "TreePineForest02"], "count": 40 } ],
                "objects": [ { "what": "Rock", "at": [60, 0], "turn": 90, "scale": 2, "raise": 5 } ] } ]
            """;
        // Die linke Hälfte liegt unter Wasser.
        var map = Gray(65, 65, (x, _) => (byte)(x < 32 ? 0 : 100));
        var plugin = Build(json, ("a.png", map));
        Assert.Equal(plugin, Build(json));
        var entries = ReadBuilt(plugin);
        var things = Cells(entries).SelectMany(cell => cell.Value.Things.Select(thing => (cell.Key, Thing: thing, Place: thing.Fields["DATA"][0]))).ToList();
        Assert.Equal(41, things.Count);
        Assert.All(things, thing => Assert.Equal(thing.Key, ((int)MathF.Floor(Real(thing.Place, 0) / 4096), Math.Min(0, (int)MathF.Floor(Real(thing.Place, 1) / 4096)))));
        var rock = Assert.Single(things, thing => BitConverter.ToUInt32(thing.Thing.Fields["NAME"][0]) == 0x301);
        // Der Punkt oben im Bild liegt im Norden.
        Assert.Equal(((60 - 32) * 128f, 32 * 128f, 1005f), (Real(rock.Place, 0), Real(rock.Place, 1), Real(rock.Place, 2)));
        Assert.Equal((MathF.PI / 2, 2f), (Real(rock.Place, 5), Real(rock.Thing.Fields["XSCL"][0], 0)));
        Assert.All(things.Where(thing => thing != rock), thing => Assert.True(Real(thing.Place, 0) >= 0 && Real(thing.Place, 2) > 500));

        var markers = entries.Where(entry => entry.Fields.ContainsKey("EDID") && entry.Kind == "REFR").ToList();
        Assert.Equal(["Isle_Start\0", "Isle_Back\0"], markers.Select(marker => Encoding.ASCII.GetString(marker.Fields["EDID"][0])));
        Assert.All(markers, marker => Assert.Equal((0x400u, "/0/1/6/8", 0x34u), (marker.Flags, marker.Groups, BitConverter.ToUInt32(marker.Fields["NAME"][0]))));
        // Unter Wasser käme man nicht gern an, deshalb liegt der Start an der Oberfläche.
        Assert.Equal(500 + 32, Real(markers[0].Fields["DATA"][0], 2), 0.1);
    }

    [Fact]
    public void Figuren_haben_Wege_von_Zelle_zu_Zelle()
    {
        // Links tiefes Meer, in der Mitte eine Wand mit einer Lücke im Norden.
        var entries = ReadBuilt(Build("""
            [ { "id": "Isle", "name": "Insel", "map": "a.png", "height": 4000, "water": 60, "creatures": [ { "what": "EncDeer", "count": 5 } ] } ]
            """, ("a.png", Fine(97, 65, (x, y) => (ushort)(x < 10 ? 0 : x is > 40 and < 50 && y > 20 ? 65535 : 20_000)))));
        var world = entries.Single(entry => entry.Kind == "WRLD").Id;
        var deer = entries.Where(entry => entry.Kind == "ACHR").ToList();
        Assert.Equal(5, deer.Count);
        Assert.All(deer, entry => Assert.Equal(0x501u, BitConverter.ToUInt32(entry.Fields["NAME"][0])));

        var meshes = new Dictionary<uint, (List<(float X, float Y, float Z)> Points, List<short[]> Triangles, List<(uint Mesh, short Triangle)> Outside)>();
        foreach (var entry in entries.Where(entry => entry.Kind == "NAVM"))
        {
            using var reader = new BinaryReader(new MemoryStream(entry.Fields["NVNM"][0]));
            List<T> Many<T>(Func<T> one) => Enumerable.Range(0, reader.ReadInt32()).Select(_ => one()).ToList();
            Assert.Equal((12, 0xA5E9A03C, world), (reader.ReadInt32(), reader.ReadUInt32(), reader.ReadUInt32()));
            var (cellY, cellX) = (reader.ReadInt16(), reader.ReadInt16());
            var points = Many(() => (X: reader.ReadSingle(), Y: reader.ReadSingle(), Z: reader.ReadSingle()));
            Assert.All(points, point => Assert.True(point.X >= cellX * 4096 && point.X <= cellX * 4096 + 4096 && point.Y >= cellY * 4096 && point.Y <= cellY * 4096 + 4096));
            var triangles = Many(() => Enumerable.Range(0, 8).Select(_ => reader.ReadInt16()).ToArray());
            var outside = Many(() => (reader.ReadUInt32() is 0 ? reader.ReadUInt32() : 0, reader.ReadInt16()));
            Assert.Equal((0, 0), (reader.ReadInt32(), reader.ReadInt32()));
            var search = reader.ReadInt32();
            reader.ReadBytes(32);
            Assert.Equal(triangles.Count, Enumerable.Range(0, search * search).SelectMany(_ => Many(reader.ReadUInt16)).Distinct().Count());
            Assert.Equal(reader.BaseStream.Length, reader.BaseStream.Position);
            meshes.Add(entry.Id, (points, triangles, outside));
        }

        // Jede Kante, hinter der es weitergeht, hat auf der anderen Seite dieselbe Kante und führt von dort zurück.
        (uint Mesh, int Triangle)? Next(uint mesh, int triangle, int edge)
        {
            var (_, triangles, outside) = meshes[mesh];
            var link = triangles[triangle][3 + edge];
            return (triangles[triangle][6] >> edge & 1) != 0 ? outside[link] : link < 0 ? null : (mesh, link);
        }

        (float, float, float)[] Edge(uint mesh, int triangle, int edge) => new[] { edge, (edge + 1) % 3 }.Select(corner => meshes[mesh].Points[meshes[mesh].Triangles[triangle][corner]]).Order().ToArray();
        var borders = 0;
        foreach (var (mesh, (_, triangles, _)) in meshes)
        {
            for (var (at, edge) = (0, 0); at < triangles.Count; (at, edge) = edge == 2 ? (at + 1, 0) : (at, edge + 1))
            {
                if (Next(mesh, at, edge) is { } next)
                {
                    var back = Assert.Single(Enumerable.Range(0, 3), other => Next(next.Mesh, next.Triangle, other) == (mesh, at));
                    Assert.Equal(Edge(mesh, at, edge), Edge(next.Mesh, next.Triangle, back));
                    borders += next.Mesh == mesh ? 0 : 1;
                }
            }
        }

        // Um die Wand herum kommt man von ganz links nach ganz rechts.
        Assert.True(borders > 0);
        var seen = new HashSet<(uint, int)>();
        var open = new Stack<(uint Mesh, int Triangle)>([(meshes.Keys.Min(), 0)]);
        while (open.TryPop(out var here))
        {
            if (seen.Add(here))
            {
                Enumerable.Range(0, 3).Select(edge => Next(here.Mesh, here.Triangle, edge)).OfType<(uint, int)>().ToList().ForEach(open.Push);
            }
        }

        var reached = seen.SelectMany(place => meshes[place.Item1].Triangles[place.Item2].Take(3).Select(corner => meshes[place.Item1].Points[corner])).ToList();
        Assert.Equal((-32 * 128f + 10 * 128, 64 * 128f), (reached.Min(point => point.X), reached.Max(point => point.X)));
        Assert.DoesNotContain(reached, point => point.X is > (44 - 32) * 128 and < (47 - 32) * 128 && point.Y < (40 - 32) * 128);

        var directory = entries.Single(entry => entry.Kind == "NAVI").Fields["NVMI"];
        Assert.Equal(meshes.Keys.Order(), directory.Select(entry => BitConverter.ToUInt32(entry)).Order());
        Assert.All(directory, entry => Assert.Equal(meshes[BitConverter.ToUInt32(entry)].Outside.Select(link => link.Mesh).Distinct().Order(),
            Enumerable.Range(0, BitConverter.ToInt32(entry, 24)).Select(at => BitConverter.ToUInt32(entry, 28 + at * 4))));
    }

    [Fact]
    public void Fernsicht_deckt_die_Welt_und_das_Meer_dahinter()
    {
        // Links Meer, nach rechts steigt es an.
        var (_, files) = BuildAll("""[ { "id": "Isle", "name": "Insel", "map": "a.png", "height": 8000, "water": 25.5 } ]""", ("a.png", Fine(257, 257, (x, _) => (ushort)(x * 255))));
        var settings = files["lodsettings/isle.lod"];
        var (west, south, stride) = (BitConverter.ToInt16(settings), BitConverter.ToInt16(settings, 2), BitConverter.ToInt32(settings, 4));
        Assert.Equal((-32, -32, 64, 4, 16), (west, south, stride, BitConverter.ToInt32(settings, 8), BitConverter.ToInt32(settings, 12)));
        Assert.Equal(16, files.Keys.Count(file => file.StartsWith("meshes/terrain/isle/isle.16.")));
        Assert.Equal(64, files.Keys.Count(file => file.StartsWith("meshes/terrain/isle/isle.8.")));
        foreach (var (file, data) in files.Where(file => file.Key.EndsWith(".btr")))
        {
            var parts = Path.GetFileNameWithoutExtension(file).Split('.').Skip(1).Select(int.Parse).ToArray();
            var nif = NifFile.Read(data);
            Assert.Equal(0, nif.Root);
            var land = nif.Blocks[1].Data;
            var (triangles, points) = (BitConverter.ToUInt16(land, 108), BitConverter.ToUInt16(land, 110));
            Assert.Equal(116 + points * 20 + triangles * 6 + 4, land.Length);
            for (var i = 0; i < triangles * 3; i++)
            {
                Assert.True(BitConverter.ToUInt16(land, 116 + points * 20 + i * 2) < points);
            }

            // Dieselbe Höhe wie im Land, das man betritt.
            for (var i = 0; i < (points == 8 ? 4 : 9); i++)
            {
                var (x, z) = (parts[1] * 32 + Real(land, 29 + i * 5) / 128 * parts[0], Real(land, 31 + i * 5) * parts[0]);
                Assert.Equal(Math.Clamp(x + 128, 0, 256) * 255 / 65535 * 8000, z, 9.0);
            }

            var isLow = Real(land, 31) * parts[0] < 800;
            Assert.Equal(isLow, nif.Blocks.Any(block => block.Type == "BSSubIndexTriShape") || nif.Blocks.Count(block => block.Type == "BSTriShape") == 2);
            var set = Encoding.Latin1.GetString(nif.Blocks[3].Data);
            Assert.Contains(files.Keys, texture => set.Contains("Data\\" + texture.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase));
        }

        Assert.True(WorldDistance.IsBuilt("Meshes/Terrain/Isle/Isle.4.0.0.btr", ["Isle"]) && !WorldDistance.IsBuilt("meshes/terrain/other/other.4.0.0.btr", ["Isle"]));
    }

    [Fact]
    public void Haeuser_stehen_in_der_Ferne_an_derselben_Stelle()
    {
        // Ein Dreieck als Fernmodell: Spitze nach Osten, im Modell selbst um 10 nach oben verschoben. Skyrim bringt eigene Modelle mit, hier ist es nachgebaut.
        byte[] Model(string texture)
        {
            var nif = NifFile.Create(NifFile.SpecialStream, "haus");
            static byte[] Numbers(params float[] values) => values.SelectMany(BitConverter.GetBytes).ToArray();
            byte[] Point(float x, float y) => [.. Numbers(x, y, 0, -1), 1, 2, 3, 4, 128, 128, 255, 128, 255, 128, 128, 128];
            nif.Add("BSFadeNode", new byte[84]);
            nif.Add("BSTriShape", [.. new byte[8], .. BitConverter.GetBytes(-1), .. new byte[4], .. Numbers(0, 0, 10, 1, 0, 0, 0, 1, 0, 0, 0, 1, 1), .. BitConverter.GetBytes(-1), .. new byte[16],
                .. BitConverter.GetBytes(-1), .. BitConverter.GetBytes(2), .. BitConverter.GetBytes(-1), .. BitConverter.GetBytes(0x1_B000_0065_0407UL), 1, 0, 3, 0, .. BitConverter.GetBytes(90),
                .. Point(100, 0), .. Point(0, 50), .. Point(0, -50), 0, 0, 1, 0, 2, 0, 0, 0, 0, 0]);
            nif.Add("BSLightingShaderProperty", [.. new byte[40], .. BitConverter.GetBytes(3), .. new byte[56]]);
            nif.Add("BSShaderTextureSet", Encoding.Latin1.GetBytes(texture));
            return nif.Write();
        }

        var models = new Dictionary<string, byte[]> { ["meshes/lod/nah.nif"] = Model("holz"), ["meshes/lod/fern.nif"] = Model("stein") };
        var distance = new WorldDistance("Isle", (-4, -4), (8, 8), null, (_, _) => 0, (_, _) => (0, 0, 1), (_, _) => (0, 0, 0), "");
        string[] both = [@"lod\nah.nif", @"lod\fern.nif", ""];
        // Das zweite Haus ist nach Süden gedreht, doppelt so groß und steht in einer anderen Zelle derselben Kachel.
        var files = distance.Buildings([new(both, 1000, 2000, 300, 0, 1), new(both, 5000, 2000, 300, MathF.PI / 2, 2), new([], 0, 0, 0, 0, 1)], models.GetValueOrDefault).ToDictionary(file => file.File, file => NifFile.Read(file.Data));
        Assert.Equal(["meshes/terrain/isle/objects/isle.4.0.0.bto", "meshes/terrain/isle/objects/isle.8.0.0.bto"], files.Keys.Order());
        foreach (var (file, nif) in files)
        {
            var level = file.Contains(".4.") ? 4 : 8;
            var shape = nif.Blocks[2].Data;
            Assert.Equal(("BSSubIndexTriShape", level, 2, 6), (nif.Blocks[2].Type, (int)Real(shape, 16), BitConverter.ToUInt16(shape, 108), BitConverter.ToUInt16(shape, 110)));
            Vector3 At(int point) => new Vector3(Real(shape, 29 + point * 7), Real(shape, 30 + point * 7), Real(shape, 31 + point * 7)) * level;
            Assert.All(new[] { (0, new Vector3(1100, 2000, 310)), (1, new(1000, 2050, 310)), (3, new(5000, 1800, 320)), (4, new(5100, 2000, 320)) },
                point => Assert.True(Vector3.Distance(point.Item2, At(point.Item1)) < 0.1, $"{point} {At(point.Item1)}"));
            // Die Richtung für das Licht dreht sich mit.
            Assert.Equal((255, 128), (shape[116 + 24], shape[116 + 25]));
            Assert.InRange(shape[116 + 3 * 28 + 25], 0, 1);
            var end = 116 + 6 * 28;
            Assert.Equal([0, 1, 2, 3, 4, 5], Enumerable.Range(0, 6).Select(i => (int)BitConverter.ToUInt16(shape, end + i * 2)));
            var cells = BitConverter.ToInt32(shape, end + 16);
            var filled = Enumerable.Range(0, cells).Select(i => (Cell: i, From: BitConverter.ToInt32(shape, end + 21 + i * 9), Count: BitConverter.ToInt32(shape, end + 25 + i * 9))).Where(cell => cell.Count > 0);
            Assert.Equal(level == 4 ? [(0, 0, 1), (4, 3, 1)] : [(0, 0, 2)], filled);
            Assert.Equal(level == 4 ? "holz" : "stein", Encoding.Latin1.GetString(nif.Blocks[4].Data));
            Assert.Equal((1000f, 5100f), (MathF.Round(Real(nif.Blocks[6].Data, 0) - Real(nif.Blocks[6].Data, 3)), MathF.Round(Real(nif.Blocks[6].Data, 0) + Real(nif.Blocks[6].Data, 3))));
        }
    }

    [Theory]
    [InlineData("""{ "id": "Isle", "name": "A" }""", "„map“ fehlt")]
    [InlineData("""{ "id": "Isle", "name": "A", "map": "a.png", "hight": 1 }""", "„hight“ gibt es nicht")]
    [InlineData("""{ "id": "Isle", "name": "A", "map": "b.png" }""", "assets/b.png fehlt")]
    [InlineData("""{ "id": "Isle", "name": "A", "map": "a.png", "height": "hoch" }""", "zwischen 0 und 60000")]
    [InlineData("""{ "id": "Isle", "name": "A", "map": "a.png", "ground": { "flat": "LSnow0" } }""", "Meintest du „LSnow01“?")]
    [InlineData("""{ "id": "Isle", "name": "A", "map": "a.png", "ground": { "flat": "Rock" } }""", "ist etwas anderes")]
    [InlineData("""{ "id": "Isle", "name": "A", "map": "a.png", "paint": "a.png" }""", "„paint“ braucht ein Bild und Farben")]
    [InlineData("""{ "id": "Isle", "name": "A", "map": "a.png", "start": [500, 1] }""", "außerhalb des Bildes")]
    [InlineData("""{ "id": "Isle", "name": "A", "map": "a.png", "objects": [ { "what": "Keyword", "at": [1, 1] } ] }""", "lässt sich nicht in die Welt stellen")]
    [InlineData("""{ "id": "Isle", "name": "A", "map": "a.png", "objects": [ { "what": "Rock" } ] }""", "fehlt „at“")]
    [InlineData("""{ "id": "Isle", "name": "A", "map": "a.png", "plants": [ { "count": 5 } ] }""", "nennt „what“")]
    public void Fehler_werden_erklaert(string world, string expected) =>
        Assert.Contains(expected, Assert.Throws<InvalidDataException>(() => Build($"[ {world} ]", ("a.png", Gray(40, 40, (_, _) => 9)))).Message);

    /// <summary>Importiert das Beispiel mit dem installierten Skyrim, falls NORDCORE_GAME auf seinen Ordner zeigt.</summary>
    [Fact]
    public void Beispiel_passt_zum_installierten_Spiel()
    {
        if (Environment.GetEnvironmentVariable("NORDCORE_GAME") is not { Length: > 0 } folder)
        {
            return;
        }

        using var archive = ModArchive.Open(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../examples/MistIsle.skmod")));
        var library = new ModLibrary(Path.Combine(_temp, "mods")) { GameData = Path.Combine(folder, "Data") };
        var mod = library.Import(archive, ModAnalysis.Of(archive));
        var entries = ReadBuilt(File.ReadAllBytes(library.FileOf(mod, "mist-isle.esp")));
        Assert.Equal(64, entries.Count(entry => entry.Kind == "LAND"));
        Assert.True(entries.Count(entry => entry.Kind == "REFR") > 400);
        // Jeder ferne Baum gehört zu einem echten an derselben Stelle, und jede Kiefer ist dabei.
        var trees = entries.Where(entry => entry.Kind == "REFR").ToDictionary(entry => entry.Id & 0xFF_FFFF, entry => entry.Fields["DATA"][0]);
        var far = 0;
        foreach (var file in mod.Files.Where(file => file.EndsWith(".btt")))
        {
            var tile = Path.GetFileNameWithoutExtension(file).Split('.').Skip(2).Select(int.Parse).ToArray();
            using var reader = new BinaryReader(File.OpenRead(library.FileOf(mod, file)));
            for (var kinds = reader.ReadInt32(); kinds > 0; kinds--)
            {
                Assert.InRange(reader.ReadInt32(), 0, 33);
                for (var count = reader.ReadInt32(); count > 0; count--, far++)
                {
                    var place = reader.ReadBytes(12);
                    reader.ReadBytes(8);
                    Assert.Equal(trees[reader.ReadUInt32()][..12], place);
                    reader.ReadBytes(8);
                    Assert.True(Real(place, 0) >= tile[0] * 4096 && Real(place, 0) <= (tile[0] + 4) * 4096 && Real(place, 1) >= tile[1] * 4096 && Real(place, 1) <= (tile[1] + 4) * 4096);
                }
            }

            Assert.Equal(reader.BaseStream.Length, reader.BaseStream.Position);
        }

        Assert.Equal(350, far);
        // Wiese ist rötlich, Schnee hell und bläulich. Auf dem Bild für die ganze Insel kommt beides vor.
        var colors = mod.Files.Where(file => file.Contains("mistisle.4.") && file.EndsWith(".dds") && !file.EndsWith("_n.dds")).SelectMany(file => File.ReadAllBytes(library.FileOf(mod, file))[128..(128 + 128 * 128 * 4)].Chunk(4)).ToList();
        Assert.Contains(colors, color => color[2] > color[0] + 40);
        Assert.Contains(colors, color => color[0] > color[2] + 20 && color[0] > 180);
        Assert.Contains("textures/terrain/mistisle/trees/mistisletreelod.dds", mod.Files);
        // Der Wachturm ist in jeder Entfernung zu sehen.
        Assert.Equal(["mistisle.16.0.0.bto", "mistisle.4.0.0.bto", "mistisle.8.0.0.bto"], mod.Files.Where(file => file.EndsWith(".bto")).Select(Path.GetFileName).Order());
        var again = Path.Combine(_temp, "again.skmod");
        SkMod.Create(mod, file => library.FileOf(mod, file), again);
        using (var packed = ModArchive.Open(again))
        {
            Assert.Equal(archive.Files.Select(file => file.Path).Order(), packed.Files.Select(file => file.Path).Order());
        }

        if (Environment.GetEnvironmentVariable("NORDCORE_OUT") is { Length: > 0 } output)
        {
            foreach (var file in mod.Files)
            {
                var target = Path.Combine(output + "-world", file);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(library.FileOf(mod, file), target, true);
            }
        }
    }
}
