using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace NordCore.Core;

/// <summary>
/// Eigene Welten aus der worlds.json einer .skmod. Aus einem Bild in Graustufen wird begehbares Land: schwarz ist tief, weiß ist hoch, ein Bildpunkt
/// ist ein Punkt im Gelände. Bodentexturen und Objekte kommen aus Skyrim oder aus der items.json derselben Mod. Beschrieben in docs/skmod.md.
/// </summary>
internal static class CustomWorlds
{
    public const string FileName = "worlds.json";

    /// <summary>So weit liegen zwei Punkte im Gelände auseinander.</summary>
    public const int Step = 128;

    private const int CellSide = 32;
    private const int LargestSide = 64;
    private const int CellSize = CellSide * Step;
    private const int QuadSide = CellSide / 2 + 1;
    /// <summary>Höhen stehen im Spiel in Achteln.</summary>
    private const int HeightUnit = 8;
    /// <summary>Mehr passt zwischen zwei Nachbarn nicht in ein Byte.</summary>
    private const int SteepestStep = 120;
    private const int MostLayers = 5;
    private const int MostPlants = 20_000;
    private const uint IdsPerWorld = 0x1_0000;
    private const uint FirstObject = LargestSide * LargestSide * 2;
    private const uint Marker = 0x34;
    private const uint Persistent = 0x400;
    private const uint Compressed = 0x40000;
    private const ushort RecordVersion = 44;
    private const uint FirstPaths = 0x8000;
    private const string Figure = "NPC_";

    private static readonly string[] Keys = ["id", "name", "map", "height", "water", "snow", "ground", "paint", "start", "plants", "creatures", "objects", "climate", "music"];
    private static readonly Dictionary<string, string> Ground = new() { ["flat"] = "LFieldGrass01", ["steep"] = "LRocks01", ["shore"] = "LCoastBeach01", ["snow"] = "LSnow01" };

    /// <summary>Was sich in die Welt stellen lässt.</summary>
    private static readonly HashSet<string> Placeable = ["STAT", "MSTT", "ACTI", "CONT", "FURN", "DOOR", "FLOR", "LIGH", "TREE", "WEAP", "ARMO", "AMMO", "ALCH", "INGR", "BOOK", "MISC", "SLGM", Figure];

    /// <summary>Eine Farbe im Bild „paint“ und der Boden, der dort liegt.</summary>
    private sealed record Paint(byte Red, byte Green, byte Blue, uint Ground);

    /// <summary>Etwas, das an einer Stelle der Welt steht. Der Ort ist in Skyrims Einheiten, die Drehung im Bogenmaß.</summary>
    private sealed record Placed(Thing What, float X, float Y, float Z, float Turn, float Scale, uint Flags = 0, string? Name = null, uint Id = 0);

    /// <summary>Was an vielen Stellen stehen kann. Von eigenen Gegenständen ist nur die Nummer bekannt.</summary>
    private sealed record Thing(uint Id, GameRecord? Record = null);

    private static InvalidDataException Problem(string id, string text) => new($"{FileName}, „{id}“: {text}");

    /// <summary>Prüft alles, was sich ohne Bilder und Spiel prüfen lässt.</summary>
    /// <exception cref="InvalidDataException">Die Meldung nennt die Stelle und was dort hilft.</exception>
    public static void Check(byte[] json) => Read(json);

    /// <summary>Die Namen aller Welten in dieser Datei.</summary>
    public static IEnumerable<string> Ids(byte[] json) => ModJson.List(json, FileName).Select(world => world.Item1);

    private static List<(string Id, JsonElement Json)> Read(byte[] json)
    {
        var worlds = ModJson.List(json, FileName);
        foreach (var (id, world) in worlds)
        {
            Known(id, world, "", Keys);
            foreach (var key in new[] { "name", "map" })
            {
                _ = ModJson.Required(world, key) ?? throw Problem(id, $"Die Angabe „{key}“ fehlt.");
            }
        }

        return worlds;
    }

    private static void Known(string id, JsonElement json, string place, string[] keys)
    {
        if (json.EnumerateObject().Select(property => property.Name).FirstOrDefault(name => !keys.Contains(name)) is { } wrong)
        {
            throw Problem(id, $"„{wrong}“ gibt es {(place.Length > 0 ? $"in „{place}“ " : "")}nicht. Möglich sind: {string.Join(", ", keys)}.");
        }
    }

    private static double Number(string id, JsonElement json, string key, double normal, double min, double max) =>
        !json.TryGetProperty(key, out var value) ? normal
        : value.ValueKind == JsonValueKind.Number && value.GetDouble() is var number && number >= min && number <= max ? number
        : throw Problem(id, $"„{key}“ muss eine Zahl zwischen {min.ToString(CultureInfo.InvariantCulture)} und {max.ToString(CultureInfo.InvariantCulture)} sein.");

    /// <summary>Baut alle Welten als eine Gruppe für das Plugin.</summary>
    /// <param name="looks">Liefert die Bilder der Mod und nimmt die Dateien der Fernsicht auf.</param>
    /// <param name="own">Die Nummern der eigenen Gegenstände.</param>
    /// <param name="newId">Vergibt eine Nummer, die am Namen hängt.</param>
    /// <returns>Die Gruppe und wie viele Einträge und Gruppen darin stehen.</returns>
    public static (byte[] Group, int Count) Build(byte[] json, GameRecords game, ItemLooks looks, IReadOnlyDictionary<string, uint> own, Func<string, uint> newId)
    {
        var file = new Writer();
        var paths = new List<byte[]>();
        file.Open("WRLD"u8, 0);
        foreach (var (index, (id, world)) in Read(json).Index())
        {
            if (own.ContainsKey(id))
            {
                throw Problem(id, $"Diese „id“ gibt es schon in der {CustomItems.FileName}.");
            }

            new Builder(id, world, game, looks, own, newId, 0x0100_0000 | IdsPerWorld * (uint)(index + 1)).Write(file, paths);
        }

        file.Close();
        return paths.Count == 0 ? (file.ToArray(), file.Count) : ([.. WorldPaths.Group(paths), .. file.ToArray()], file.Count + 2);
    }

    /// <summary>Schreibt verschachtelte Gruppen und trägt ihre Länge nach.</summary>
    private sealed class Writer
    {
        private readonly MemoryStream _data = new();
        private readonly Stack<long> _open = new();

        public int Count { get; private set; }

        public void Open(ReadOnlySpan<byte> label, int kind)
        {
            _open.Push(_data.Position);
            _data.Write("GRUP"u8);
            _data.Write(new byte[4]);
            _data.Write(label);
            _data.Write(BitConverter.GetBytes(kind));
            _data.Write(new byte[8]);
            Count++;
        }

        public void Open(uint label, int kind) => Open(BitConverter.GetBytes(label), kind);

        public void Close()
        {
            var start = _open.Pop();
            var end = _data.Position;
            _data.Position = start + 4;
            _data.Write(BitConverter.GetBytes((uint)(end - start)));
            _data.Position = end;
        }

        public void Record(string kind, uint id, IEnumerable<(string Type, byte[] Data)> fields, uint flags = 0)
        {
            var record = CustomItems.Record(kind, id, RecordVersion, fields.ToList(), flags);
            if ((flags & Compressed) != 0)
            {
                using var packed = new MemoryStream();
                packed.Write(BitConverter.GetBytes((uint)(record.Length - 24)));
                using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
                {
                    zlib.Write(record, 24, record.Length - 24);
                }

                record = [.. record.AsSpan(0, 24), .. packed.ToArray()];
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(4), (uint)(record.Length - 24));
            }

            _data.Write(record);
            Count++;
        }

        public byte[] ToArray() => _data.ToArray();
    }

    private sealed class Builder
    {
        private readonly string _id;
        private readonly JsonElement _json;
        private readonly GameRecords _game;
        private readonly ItemLooks _looks;
        private readonly IReadOnlyDictionary<string, uint> _own;
        private readonly Func<string, uint> _newId;
        private readonly uint _firstId;

        /// <summary>Zellen von West nach Ost und von Süd nach Nord. Die mittlere liegt um den Nullpunkt der Welt.</summary>
        private readonly int _cellsX, _cellsY, _firstX, _firstY;
        /// <summary>Punkte im Gelände, zeilenweise von Süden nach Norden.</summary>
        private readonly int _width, _depth;
        private readonly int[] _heights;
        /// <summary>Wo das Bild im Gelände beginnt. Ringsum setzt sich sein Rand fort.</summary>
        private readonly int _imageX, _imageY, _imageHeight;
        private readonly double _height;
        private readonly double? _water, _snow;

        public Builder(string id, JsonElement json, GameRecords game, ItemLooks looks, IReadOnlyDictionary<string, uint> own, Func<string, uint> newId, uint firstId)
        {
            (_id, _json, _game, _looks, _own, _newId, _firstId) = (id, json, game, looks, own, newId, firstId);
            _height = Number(id, json, "height", 4000, 0, 60_000);
            // Der Spieler liest den Grauwert in seinem Malprogramm ab, also 0 bis 255.
            double? Level(string key) => json.TryGetProperty(key, out _) ? Number(id, json, key, 0, 0, 255) / 255 * _height : null;
            (_water, _snow) = (Level("water"), Level("snow"));

            var map = Image("map", _json.GetProperty("map").GetString()!);
            const int largest = LargestSide * CellSide + 1;
            if (map.Width < 2 || map.Height < 2 || map.Width > largest || map.Height > largest)
            {
                throw Problem(id, $"„map“ ist {map.Width} × {map.Height} Punkte groß. Möglich sind 2 bis {largest} auf jeder Seite.");
            }

            (_cellsX, _cellsY) = ((map.Width - 2) / CellSide + 1, (map.Height - 2) / CellSide + 1);
            (_firstX, _firstY) = (-(_cellsX / 2), -(_cellsY / 2));
            (_width, _depth) = (_cellsX * CellSide + 1, _cellsY * CellSide + 1);
            (_imageX, _imageY, _imageHeight) = ((_width - map.Width) / 2, (_depth - map.Height) / 2, map.Height);
            _heights = Heights(map);
        }

        private ImagePixels Image(string key, string name)
        {
            if (!ImageTexture.IsImage(name))
            {
                throw Problem(_id, $"„{key}“ muss ein Bild als .png oder .jpg sein.");
            }

            var data = _looks.Asset(name) ?? throw Problem(_id, $"„{key}“: Die Datei assets/{name} fehlt.");
            try
            {
                return ImagePixels.Read(data);
            }
            catch (InvalidDataException e)
            {
                throw Problem(_id, $"assets/{name}: {e.Message}");
            }
        }

        private uint Find(string key, string name, string kind)
        {
            var found = _game.Find(name);
            return found?.Kind == kind ? found.Id : throw Problem(_id, $"„{key}“: „{name}“ {(found is null ? $"gibt es in Skyrim nicht.{_game.Suggest(name)}" : "ist etwas anderes.")}");
        }

        private string? Text(string key, JsonElement json) => !json.TryGetProperty(key, out var value) ? null
            : value.ValueKind == JsonValueKind.String ? value.GetString() : throw Problem(_id, $"„{key}“ muss ein Text sein.");

        private int[] Heights(ImagePixels map)
        {
            var exact = new double[_width * _depth];
            for (var y = 0; y < _depth; y++)
            {
                for (var x = 0; x < _width; x++)
                {
                    exact[y * _width + x] = map.Gray(Math.Clamp(x - _imageX, 0, map.Width - 1), Math.Clamp(map.Height - 1 - (y - _imageY), 0, map.Height - 1)) * _height;
                }
            }

            // Bei 256 Graustufen wäre jeder Hang eine Treppe. Feinere Bilder bleiben, wie sie sind.
            for (var round = 0; round < (map.IsFine ? 0 : 3); round++)
            {
                exact = Smooth(exact);
            }

            var heights = exact.Select(height => (int)Math.Round(height / HeightUnit)).ToArray();
            // Steiler als erlaubt wird abgeflacht: Kein Punkt liegt höher als sein tiefster Nachbar plus ein Schritt.
            void Lower(int at, int other) => heights[at] = Math.Min(heights[at], heights[other] + SteepestStep);
            for (var at = 0; at < heights.Length; at++)
            {
                if (at % _width > 0)
                {
                    Lower(at, at - 1);
                }

                if (at >= _width)
                {
                    Lower(at, at - _width);
                }
            }

            for (var at = heights.Length - 1; at >= 0; at--)
            {
                if (at % _width < _width - 1)
                {
                    Lower(at, at + 1);
                }

                if (at + _width < heights.Length)
                {
                    Lower(at, at + _width);
                }
            }

            return heights;
        }

        private double[] Smooth(double[] values)
        {
            var result = new double[values.Length];
            for (var y = 0; y < _depth; y++)
            {
                for (var x = 0; x < _width; x++)
                {
                    var (sum, count) = (0.0, 0);
                    for (var dy = Math.Max(0, y - 1); dy <= Math.Min(_depth - 1, y + 1); dy++)
                    {
                        for (var dx = Math.Max(0, x - 1); dx <= Math.Min(_width - 1, x + 1); dx++)
                        {
                            sum += values[dy * _width + dx];
                            count++;
                        }
                    }

                    result[y * _width + x] = sum / count;
                }
            }

            return result;
        }

        private float HeightAt(int x, int y) => _heights[Math.Clamp(y, 0, _depth - 1) * _width + Math.Clamp(x, 0, _width - 1)] * HeightUnit;

        /// <summary>Die Höhe zwischen vier Punkten.</summary>
        private float HeightAt(double x, double y)
        {
            var (left, low) = ((int)Math.Floor(x), (int)Math.Floor(y));
            var (dx, dy) = (x - left, y - low);
            return (float)((HeightAt(left, low) * (1 - dx) + HeightAt(left + 1, low) * dx) * (1 - dy) + (HeightAt(left, low + 1) * (1 - dx) + HeightAt(left + 1, low + 1) * dx) * dy);
        }

        private (float X, float Y, float Z) Normal(int x, int y)
        {
            var (dx, dy) = (HeightAt(x - 1, y) - HeightAt(x + 1, y), HeightAt(x, y - 1) - HeightAt(x, y + 1));
            var length = MathF.Sqrt(dx * dx + dy * dy + 4f * Step * Step);
            return (dx / length, dy / length, 2 * Step / length);
        }

        private float PlaceX(double x) => (float)((x + _firstX * CellSide) * Step);

        private float PlaceY(double y) => (float)((y + _firstY * CellSide) * Step);

        /// <summary>Ein Punkt im Bild, wie ihn Malprogramme anzeigen: von links und von oben gezählt.</summary>
        private (double X, double Y) Point(string key, JsonElement json)
        {
            if (json.ValueKind != JsonValueKind.Array || json.GetArrayLength() != 2 || json.EnumerateArray().Any(part => part.ValueKind != JsonValueKind.Number))
            {
                throw Problem(_id, $"„{key}“ ist ein Punkt im Bild, zum Beispiel [120, 80]: von links und von oben gezählt.");
            }

            var (x, y) = (json[0].GetDouble() + _imageX, _imageHeight - 1 - json[1].GetDouble() + _imageY);
            return x >= 0 && y >= 0 && x <= _width - 1 && y <= _depth - 1 ? (x, y) : throw Problem(_id, $"„{key}“: Der Punkt liegt außerhalb des Bildes.");
        }

        public void Write(Writer file, List<byte[]> paths)
        {
            var world = _newId(_id);
            var (grounds, layers, painted) = Layers();
            var objects = Objects();
            objects.AddRange(Spread("plants", painted, objects.Count));
            objects.AddRange(Spread("creatures", painted, objects.Count));
            var ways = new WorldPaths((_cellsX, _cellsY), (float?)_water, HeightAt, (x, y) => _firstId + FirstPaths + (uint)(y * LargestSide + x));
            objects.ForEach(item => Block(ways, item));

            float[] low = [PlaceX(0), PlaceY(0)], high = [PlaceX(_width - 1), PlaceY(_depth - 1)];
            var ground = _heights.Min() * (float)HeightUnit;
            var sea = _water is { } water ? (float)water : ground - 10_000;
            byte[] Floats(params float[] values) => values.SelectMany(BitConverter.GetBytes).ToArray();
            byte[] Id(uint id) => BitConverter.GetBytes(id);
            var defaultWater = Find("water", "DefaultWater", "WATR");
            file.Record("WRLD", world, [
                ("EDID", CustomItems.Ascii(_id)), ("FULL", CustomItems.Utf8(_json.GetProperty("name").GetString()!)),
                ("CNAM", Id(Find("climate", Text("climate", _json) ?? "SkyrimClimate", "CLMT"))), ("NAM2", Id(defaultWater)), ("NAM3", Id(defaultWater)), ("NAM4", Floats(sea)),
                ("DNAM", Floats(Math.Min(ground, sea) - 4096, sea)), ("ONAM", Floats(1, 0, 0, 0)), ("NAMA", Floats(1)), ("DATA", [0]), ("NAM0", Floats(low)), ("NAM9", Floats(high)),
                ("ZNAM", Id(Find("music", Text("music", _json) ?? "MUSExploreForestPine", "MUSC")))]);

            file.Open(world, 1);
            byte[] CellPlace(int x, int y) => [.. BitConverter.GetBytes(x), .. BitConverter.GetBytes(y), .. new byte[4]];
            List<(string, byte[])> Cell(int x, int y) => [("DATA", BitConverter.GetBytes((ushort)(_water is null ? 0 : 2))), ("XCLC", CellPlace(x, y)), ("LTMP", new byte[4]), ("XCLW", Floats(sea))];

            // Was Skripte jederzeit erreichen sollen, liegt in einer eigenen Zelle, die immer geladen ist.
            var always = _newId(_id + "_Always");
            file.Record("CELL", always, Cell(0, 0), Persistent);
            file.Open(always, 6);
            file.Open(always, 8);
            foreach (var marker in Markers())
            {
                Place(file, marker, marker.Id);
            }

            file.Close();
            file.Close();

            var number = _firstId + FirstObject;
            // Was genau auf dem Rand steht, gehört noch zur letzten Zelle.
            int CellOf(float place, int first, int count) => Math.Clamp((int)MathF.Floor(place / CellSize), first, first + count - 1);
            var byCell = objects.Select(item => (Item: item, Id: number++)).ToLookup(entry => (CellOf(entry.Item.X, _firstX, _cellsX), CellOf(entry.Item.Y, _firstY, _cellsY)));
            var cells = from y in Enumerable.Range(_firstY, _cellsY) from x in Enumerable.Range(_firstX, _cellsX) select (X: x, Y: y);
            byte[] Label(int x, int y) => [.. BitConverter.GetBytes((short)y), .. BitConverter.GetBytes((short)x)];
            foreach (var block in cells.GroupBy(cell => (X: cell.X >> 5, Y: cell.Y >> 5)))
            {
                file.Open(Label(block.Key.X, block.Key.Y), 4);
                foreach (var part in block.GroupBy(cell => (X: cell.X >> 3, Y: cell.Y >> 3)))
                {
                    file.Open(Label(part.Key.X, part.Key.Y), 5);
                    foreach (var (x, y) in part)
                    {
                        var place = (uint)((y - _firstY) * LargestSide + x - _firstX);
                        file.Record("CELL", _firstId + place, Cell(x, y));
                        file.Open(_firstId + place, 6);
                        file.Open(_firstId + place, 9);
                        file.Record("LAND", _firstId + LargestSide * LargestSide + place, Land((x - _firstX) * CellSide, (y - _firstY) * CellSide, grounds, layers), Compressed);
                        if (ways.Build(x - _firstX, y - _firstY, world, (_firstX, _firstY)) is { } built)
                        {
                            file.Record("NAVM", _firstId + FirstPaths + place, [("NVNM", built.Mesh)], Compressed);
                            paths.Add(built.Entry);
                        }

                        foreach (var (item, id) in byCell[(x, y)])
                        {
                            Place(file, item, id);
                        }

                        file.Close();
                        file.Close();
                    }

                    file.Close();
                }

                file.Close();
            }

            file.Close();
            AddDistance(grounds, layers, byCell.SelectMany(cell => cell).Where(entry => entry.Item.What.Record?.Kind == "TREE")
                .Select(entry => new WorldDistance.Tree(entry.Item.What.Record!.Name, entry.Id, entry.Item.X, entry.Item.Y, entry.Item.Z, entry.Item.Turn, entry.Item.Scale)),
                [.. byCell.SelectMany(cell => cell).Where(entry => entry.Item.What.Record is not null)
                    .Select(entry => new WorldDistance.Thing(WorldDistance.ModelsOf(entry.Item.What.Record!), entry.Item.X, entry.Item.Y, entry.Item.Z, entry.Item.Turn, entry.Item.Scale))]);
        }

        private void AddDistance(List<uint> grounds, List<float[]> layers, IEnumerable<WorldDistance.Tree> trees, IReadOnlyList<WorldDistance.Thing> things)
        {
            var colors = grounds.ConvertAll(_looks.GroundColor);
            (byte, byte, byte) Color(int x, int y)
            {
                var at = Math.Clamp(y, 0, _depth - 1) * _width + Math.Clamp(x, 0, _width - 1);
                var (red, green, blue) = ((float)colors[0].Red, (float)colors[0].Green, (float)colors[0].Blue);
                for (var i = 1; i < colors.Count; i++)
                {
                    var cover = layers[i][at];
                    (red, green, blue) = (red + (colors[i].Red - red) * cover, green + (colors[i].Green - green) * cover, blue + (colors[i].Blue - blue) * cover);
                }

                // Skyrim zeigt Land in der Nähe doppelt so hell wie seine Textur, die Fernsicht dagegen genau so, wie sie ist.
                static byte Bright(float value) => (byte)Math.Min(255, value * 2);
                return (Bright(red), Bright(green), Bright(blue));
            }

            var distance = new WorldDistance(_id, (_firstX, _firstY), (_cellsX, _cellsY), (float?)_water, HeightAt, Normal, Color, _looks.Textures);
            foreach (var (target, data) in distance.Build().Concat(distance.Forest(trees, _looks.OfGame)).Concat(distance.Buildings(things, _looks.OfGame)))
            {
                _looks.Files[target] = data;
            }
        }

        /// <summary>Um Großes laufen Figuren herum. Kleines und Pflanzen, durch die man geht, stören nicht.</summary>
        private void Block(WorldPaths ways, Placed item)
        {
            if (item.What.Record is not { } record || record.Kind == Figure || record.Fields().Find(field => field.Type == "OBND").Data is not { Length: 12 } bounds)
            {
                return;
            }

            float Bound(int index) => BitConverter.ToInt16(bounds, index * 2) * item.Scale;
            var (x, y) = (item.X / Step - _firstX * CellSide, item.Y / Step - _firstY * CellSide);
            if (record.Kind == "TREE")
            {
                // Der Umriss ist die Krone, im Weg steht nur der Stamm.
                if (Bound(5) > 300)
                {
                    ways.Block(x, y);
                }

                return;
            }

            if (Bound(5) < 40 || (Bound(3) - Bound(0) < 48 && Bound(4) - Bound(1) < 48))
            {
                return;
            }

            // Skyrim dreht im Uhrzeigersinn.
            var (sin, cos) = (MathF.Sin(item.Turn), MathF.Cos(item.Turn));
            for (var alongX = Bound(0); alongX <= Bound(3) + Step; alongX += Step)
            {
                for (var alongY = Bound(1); alongY <= Bound(4) + Step; alongY += Step)
                {
                    var (atX, atY) = (Math.Min(alongX, Bound(3)), Math.Min(alongY, Bound(4)));
                    ways.Block(x + (atX * cos + atY * sin) / Step, y + (atY * cos - atX * sin) / Step);
                }
            }
        }

        private static void Place(Writer file, Placed item, uint id)
        {
            var fields = new List<(string, byte[])>();
            if (item.Name is { } name)
            {
                fields.Add(("EDID", CustomItems.Ascii(name)));
            }

            fields.Add(("NAME", BitConverter.GetBytes(item.What.Id)));
            if (item.Scale != 1)
            {
                fields.Add(("XSCL", BitConverter.GetBytes(item.Scale)));
            }

            fields.Add(("DATA", new[] { item.X, item.Y, item.Z, 0, 0, item.Turn }.SelectMany(BitConverter.GetBytes).ToArray()));
            file.Record(item.What.Record?.Kind == Figure ? "ACHR" : "REFR", id, fields, item.Flags);
        }

        /// <summary>Hier kommt man an, und hierhin merkt sich „travel“ den Rückweg.</summary>
        private IEnumerable<Placed> Markers()
        {
            var (x, y) = _json.TryGetProperty("start", out var start) ? Point("start", start) : ((_width - 1) / 2.0, (_depth - 1) / 2.0);
            var place = new Placed(new Thing(Marker), PlaceX(x), PlaceY(y), Math.Max(HeightAt(x, y), (float)(_water ?? double.MinValue)) + 32, 0, 1, Persistent);
            yield return place with { Name = _id + "_Start", Id = _newId(_id + "_Start") };
            yield return place with { Name = _id + "_Back", Id = _newId(_id + "_Back") };
        }

        /// <summary>Wie stark jeder Boden an jedem Punkt deckt. Der erste liegt unter allen anderen.</summary>
        private (List<uint> Grounds, List<float[]> Layers, bool[] Painted) Layers()
        {
            var names = new Dictionary<string, string>(Ground);
            if (_json.TryGetProperty("ground", out var ground))
            {
                if (ground.ValueKind != JsonValueKind.Object)
                {
                    throw Problem(_id, "„ground“ gehört in geschweifte Klammern, zum Beispiel { \"flat\": \"LSnow01\" }.");
                }

                Known(_id, ground, "ground", [.. Ground.Keys]);
                foreach (var part in ground.EnumerateObject())
                {
                    names[part.Name] = Text(part.Name, ground)!;
                }
            }

            uint Of(string key) => Find(key, names[key], "LTEX");
            float[] Layer(Func<int, int, double> cover)
            {
                var layer = new float[_width * _depth];
                for (var at = 0; at < layer.Length; at++)
                {
                    layer[at] = (float)Math.Clamp(cover(at % _width, at / _width), 0, 1);
                }

                return layer;
            }

            var grounds = new List<uint> { Of("flat") };
            var layers = new List<float[]> { Array.Empty<float>() };
            if (_snow is { } snow)
            {
                grounds.Add(Of("snow"));
                layers.Add(Layer((x, y) => (HeightAt(x, y) - snow) / 300 + Rough(x, y) - 0.5));
            }

            // Ab etwa 35 Grad beginnt der Fels, ab 45 liegt er ganz frei.
            grounds.Add(Of("steep"));
            layers.Add(Layer((x, y) => (0.82 - Normal(x, y).Z) / 0.11 + (Rough(x, y) - 0.5) * 0.4));
            if (_water is { } water)
            {
                grounds.Add(Of("shore"));
                layers.Add(Layer((x, y) => (water + 150 - HeightAt(x, y)) / 100 + Rough(x, y) - 0.5));
            }

            var painted = new bool[_width * _depth];
            if (_json.TryGetProperty("paint", out var paint))
            {
                var (image, colors) = Paints(paint);
                var covers = colors.ConvertAll(_ => new float[_width * _depth]);
                for (var at = 0; at < painted.Length; at++)
                {
                    // Das Bild darf eine andere Größe haben als „map“.
                    var x = Math.Clamp((at % _width - _imageX + 0.5) / (_width - 2 * _imageX), 0, 0.9999);
                    var y = Math.Clamp((_imageHeight - 1 - (at / _width - _imageY) + 0.5) / _imageHeight, 0, 0.9999);
                    var (red, green, blue) = image.Color((int)(x * image.Width), (int)(y * image.Height));
                    var (best, distance) = colors.Select((color, index) => (index, Math.Abs(color.Red - red) + Math.Abs(color.Green - green) + Math.Abs(color.Blue - blue))).MinBy(entry => entry.Item2);
                    if (distance <= 60)
                    {
                        (covers[best][at], painted[at]) = (1, true);
                    }
                }

                grounds.AddRange(colors.Select(color => color.Ground));
                layers.AddRange(covers);
            }

            return (grounds, layers, painted);
        }

        private (ImagePixels Image, List<Paint> Colors) Paints(JsonElement paint)
        {
            if (paint.ValueKind != JsonValueKind.Object || Text("image", paint) is not { } name || !paint.TryGetProperty("colors", out var colors)
                || colors.ValueKind != JsonValueKind.Object || !colors.EnumerateObject().Any())
            {
                throw Problem(_id, "„paint“ braucht ein Bild und Farben, zum Beispiel { \"image\": \"wege.png\", \"colors\": { \"#FF0000\": \"LDirtPath01\" } }.");
            }

            Known(_id, paint, "paint", ["image", "colors"]);
            return (Image("paint", name), colors.EnumerateObject().Select(color =>
                color.Name.Length == 7 && color.Name[0] == '#' && uint.TryParse(color.Name[1..], NumberStyles.AllowHexSpecifier, null, out var rgb)
                    ? new Paint((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, Find(color.Name, Text(color.Name, colors)!, "LTEX"))
                    : throw Problem(_id, $"„{color.Name}“ ist keine Farbe. Schreibe sie wie \"#FF0000\".")).ToList());
        }

        /// <summary>Etwas Unruhe für die Ränder, für dieselbe Stelle immer gleich. Zwischen 0 und 1.</summary>
        private static double Rough(int x, int y)
        {
            var hash = (uint)(x * 374761393 + y * 668265263);
            hash = (hash ^ hash >> 13) * 1274126177;
            return (hash ^ hash >> 16) / (double)uint.MaxValue;
        }

        private List<(string, byte[])> Land(int left, int low, List<uint> grounds, List<float[]> layers)
        {
            const int side = CellSide + 1;
            var normals = new byte[side * side * 3];
            var heights = new byte[4 + side * side + 3];
            // Gespeichert ist nur der Unterschied zum linken Nachbarn, am linken Rand zum unteren.
            int At(int x, int y) => _heights[(low + y) * _width + left + x];
            BinaryPrimitives.WriteSingleLittleEndian(heights, At(0, 0));
            for (var y = 0; y < side; y++)
            {
                for (var x = 0; x < side; x++)
                {
                    var at = y * side + x;
                    var (nx, ny, nz) = Normal(left + x, low + y);
                    (normals[at * 3], normals[at * 3 + 1], normals[at * 3 + 2]) = ((byte)(sbyte)MathF.Round(nx * 127), (byte)(sbyte)MathF.Round(ny * 127), (byte)(sbyte)MathF.Round(nz * 127));
                    heights[4 + at] = (byte)(sbyte)(x > 0 ? At(x, y) - At(x - 1, y) : y > 0 ? At(0, y) - At(0, y - 1) : 0);
                }
            }

            // Höhen, Farben und Boden sind vorhanden, so steht es in Skyrims eigenem Land. Weiß lässt die Farben, wie sie sind.
            var fields = new List<(string, byte[])> { ("DATA", [0x1F, 0, 0, 0]), ("VNML", normals), ("VHGT", heights), ("VCLR", Enumerable.Repeat((byte)255, normals.Length).ToArray()) };
            for (var quarter = 0; quarter < 4; quarter++)
            {
                byte[] Head(uint ground, short layer) => [.. BitConverter.GetBytes(ground), (byte)quarter, 0, .. BitConverter.GetBytes(layer)];
                fields.Add(("BTXT", Head(grounds[0], -1)));
                var (x0, y0) = (left + quarter % 2 * (QuadSide - 1), low + quarter / 2 * (QuadSide - 1));
                var used = layers.Skip(1).Select((layer, index) => (Ground: grounds[index + 1], Order: index, Points: Covered(layer, x0, y0))).Where(layer => layer.Points.Count > 0)
                    // Mehr Böden auf einmal zeigt Skyrim nicht. Was am wenigsten deckt, fällt weg.
                    .OrderByDescending(layer => layer.Points.Sum(point => point.Cover)).Take(MostLayers).OrderBy(layer => layer.Order);
                foreach (var (number, layer) in used.Index())
                {
                    fields.Add(("ATXT", Head(layer.Ground, (short)number)));
                    fields.Add(("VTXT", layer.Points.SelectMany(point => (byte[])[.. BitConverter.GetBytes((uint)point.At), .. BitConverter.GetBytes(point.Cover)]).ToArray()));
                }
            }

            return fields;
        }

        private List<(int At, float Cover)> Covered(float[] layer, int left, int low)
        {
            var points = new List<(int, float)>();
            for (var at = 0; at < QuadSide * QuadSide; at++)
            {
                if (layer[(low + at / QuadSide) * _width + left + at % QuadSide] is var cover and > 0.02f)
                {
                    points.Add((at, cover));
                }
            }

            return points;
        }

        private Thing ThingOf(string name) => _own.TryGetValue(name, out var own) ? new Thing(own)
            : _game.Find(name) is not { } found ? throw Problem(_id, $"„{name}“ gibt es weder in Skyrim noch in der {CustomItems.FileName} dieser Mod.{_game.Suggest(name)}")
            : Placeable.Contains(found.Kind) ? new Thing(found.Id, found) : throw Problem(_id, $"„{name}“ lässt sich nicht in die Welt stellen.");

        private IEnumerable<JsonElement> Entries(string key, params string[] keys)
        {
            if (!_json.TryGetProperty(key, out var list))
            {
                return [];
            }

            if (list.ValueKind != JsonValueKind.Array || list.EnumerateArray().Any(entry => entry.ValueKind != JsonValueKind.Object))
            {
                throw Problem(_id, $"„{key}“ muss eine Liste sein: [ {{ … }}, {{ … }} ].");
            }

            foreach (var entry in list.EnumerateArray())
            {
                Known(_id, entry, key, keys);
            }

            return list.EnumerateArray();
        }

        private List<Placed> Objects() => Entries("objects", "what", "at", "turn", "scale", "raise").Select(entry =>
        {
            var what = ThingOf(ModJson.Required(entry, "what") ?? throw Problem(_id, "In „objects“ fehlt „what“, der Name des Objekts."));
            var (x, y) = Point("at", entry.TryGetProperty("at", out var at) ? at : throw Problem(_id, "In „objects“ fehlt „at“, zum Beispiel [120, 80]."));
            return new Placed(what, PlaceX(x), PlaceY(y), HeightAt(x, y) + (float)Number(_id, entry, "raise", 0, -100_000, 100_000),
                (float)(Number(_id, entry, "turn", 0, -360, 360) * Math.PI / 180), (float)Number(_id, entry, "scale", 1, 0.01, 10));
        }).ToList();

        /// <summary>Verteilt etwas über das Land, immer gleich.</summary>
        private IEnumerable<Placed> Spread(string key, bool[] painted, int objects)
        {
            var total = objects;
            foreach (var (index, entry) in Entries(key, "what", "count", "scale").Index())
            {
                var names = entry.TryGetProperty("what", out var what) && what.ValueKind == JsonValueKind.Array ? what.EnumerateArray().ToList() : [what];
                if (names.Count == 0 || names.Any(name => name.ValueKind != JsonValueKind.String))
                {
                    throw Problem(_id, $"In „{key}“ nennt „what“ eine oder mehrere Sorten, zum Beispiel [{(key == "plants" ? "\"TreePineForest01\", \"TreePineForest02\"" : "\"EncWolf\", \"EncDeer\"")}].");
                }

                var things = names.ConvertAll(name => ThingOf(name.GetString()!));
                var count = (int)Number(_id, entry, "count", 100, 1, MostPlants);
                var scale = Number(_id, entry, "scale", 1, 0.01, 10);
                if ((total += count) > MostPlants)
                {
                    throw Problem(_id, $"Mehr als {MostPlants} Pflanzen, Tiere und Objekte passen nicht in eine Welt.");
                }

                // Immer dieselbe Zahlenfolge, damit überall dieselbe Welt entsteht.
                var random = new Random((int)_id.Aggregate(17u + (uint)index, (hash, letter) => hash * 31 + letter) ^ (key == "plants" ? 0 : 0x5EED));
                for (var (placed, tries) = (0, 0); placed < count && tries < count * 30; tries++)
                {
                    var (x, y) = (random.NextDouble() * (_width - 1), random.NextDouble() * (_depth - 1));
                    var (nearX, nearY) = ((int)Math.Round(x), (int)Math.Round(y));
                    // Nur auf festem, nicht zu steilem Boden und nicht auf gemalten Wegen.
                    if (HeightAt(x, y) < (_water ?? double.MinValue) + 100 || Normal(nearX, nearY).Z < 0.85 || painted[nearY * _width + nearX])
                    {
                        continue;
                    }

                    placed++;
                    yield return new Placed(things[random.Next(things.Count)], PlaceX(x), PlaceY(y), HeightAt(x, y) - 8, (float)(random.NextDouble() * Math.Tau),
                        (float)(scale * (0.8 + random.NextDouble() * 0.4)));
                }
            }
        }
    }
}
