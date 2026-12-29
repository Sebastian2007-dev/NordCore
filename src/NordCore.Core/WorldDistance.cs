using System.Text;

namespace NordCore.Core;

/// <summary>
/// Die Fernsicht einer eigenen Welt. Skyrim zeigt nur die Zellen um den Spieler ganz, alles dahinter kommt aus groben Kacheln: Modelle mit einer
/// Textur für Farbe und Schatten. Eine Kachel der Stufe 4 ist 4 × 4 Zellen groß, weiter weg folgen die Stufen 8 und 16.
/// </summary>
/// <param name="height">Die Höhe an einem Punkt im Gelände. Jenseits des Randes gilt der Rand.</param>
/// <param name="normal">Wohin der Boden dort zeigt.</param>
/// <param name="color">Die Farbe des Bodens dort.</param>
/// <param name="textures">Der Ordner für die Texturen unter Data.</param>
internal sealed class WorldDistance(string world, (int X, int Y) first, (int X, int Y) cells, float? water, Func<int, int, float> height,
    Func<int, int, (float X, float Y, float Z)> normal, Func<int, int, (byte Red, byte Green, byte Blue)> color, string textures)
{
    private const int CellSide = 32;
    /// <summary>Jede Kachel misst im Modell gleich viel und wird mit ihrer Stufe vergrößert.</summary>
    private const float Side = 4096;
    private const int Parts = 32;
    private const int TextureSide = 128;
    /// <summary>So viele Zellen gehen Meer oder Land hinter dem Rand der Welt mindestens weiter.</summary>
    private const int Beyond = 24;
    /// <summary>Weiter vom Rand weg kommt niemand den feinsten Kacheln nahe genug.</summary>
    private const int FineBeyond = 16;
    /// <summary>So tief hängt der Saum, der Ritzen zwischen verschieden groben Kacheln schließt.</summary>
    private const float Hem = 250;
    private const ulong WithTexture = 0x3000_0000_0405, OnlyPlaces = 0x1000_0000_0004;
    private static readonly int[] Levels = [4, 8, 16];

    /// <summary>Die Bäume, von denen Skyrim ein Bild für die Ferne hat, in der Reihenfolge seiner Liste für Himmelsrand.</summary>
    private static readonly string[] Trees = ["TreePineForestSnowL05", "TreePineForestSnowL03", "TreePineForestSnowL02", "TreePineForestSnowL04", "TreePineForestSnow03",
        "TreePineForestSnow02", "TreePineForestSnow05", "TreePineForestSnow04", "TreePineForest04", "TreePineForest03", "TreePineForest05", "TreePineForest02",
        "TreePineForest03Dead", "TreePineForest05Dead", "TreePineForest02Dead", "TreePineForestSnow03Dead", "TreePineForestSnow01", "TreePineForestSnowL02Dead",
        "TreePineForestSnow04Dead", "TreePineForestSnow02Dead", "TreePineForestSnowL01", "TreePineForestSnowL03Dead", "TreePineForestSnowL04Dead", "TreePineForest04Dead",
        "TreePineForest01", "TreePineForestSnowL05Dead", "TreePineForestSnow05Dead", "TreePineForestSnowL01Dead", "TreePineForest01Dead", "TreeAspen05", "TreeAspen01",
        "TreeAspen06", "TreeAspen02", "TreeAspen03"];

    /// <summary>Skyrims eigene Liste und das Bild, auf dem alle fernen Bäume zu sehen sind.</summary>
    private const string TreeList = "meshes/terrain/tamriel/trees/tamriel.lst", TreePicture = "textures/terrain/tamriel/trees/tamrieltreelod.dds";

    private readonly HashSet<string> _plain = [];

    /// <summary>Ein Baum, wie er in der Welt steht. Die Nummer verbindet ihn mit dem echten, damit nie beide zugleich zu sehen sind.</summary>
    public sealed record Tree(string Name, uint Id, float X, float Y, float Z, float Turn, float Scale);

    /// <summary>Ob NordCore diese Datei für eine der Welten baut.</summary>
    public static bool IsBuilt(string target, IEnumerable<string> worlds) => worlds.Any(world =>
        target.StartsWith(MeshesOf(world), StringComparison.OrdinalIgnoreCase) || target.StartsWith(TreePictureOf(world), StringComparison.OrdinalIgnoreCase) || target.Equals(SettingsOf(world), StringComparison.OrdinalIgnoreCase));

    private static string MeshesOf(string world) => $"meshes/terrain/{world.ToLowerInvariant()}/";

    private static string TreePictureOf(string world) => $"textures/terrain/{world.ToLowerInvariant()}/trees/{world.ToLowerInvariant()}treelod.dds";

    private static string SettingsOf(string world) => $"lodsettings/{world.ToLowerInvariant()}.lod";

    /// <summary>Die Kachel der feinsten Stufe, in der etwas steht, nach ihrer südwestlichen Zelle.</summary>
    private (int X, int Y) TileOf(float x, float y)
    {
        const float size = CellSide * CustomWorlds.Step;
        var (west, south, _) = Area();
        int Cell(float place, int from) => from + (int)MathF.Floor((place / size - from) / Levels[0]) * Levels[0];
        return (Cell(x, west), Cell(y, south));
    }

    /// <summary>Alle Bäume, die Skyrim aus der Ferne zeigen kann. Bilder und Liste kommen aus dem installierten Spiel.</summary>
    /// <param name="read">Liest eine Datei aus Skyrims Archiven oder liefert null.</param>
    public IEnumerable<(string File, byte[] Data)> Forest(IEnumerable<Tree> trees, Func<string, byte[]?> read)
    {
        var known = trees.Select(tree => (Tree: tree, Kind: Array.IndexOf(Trees, tree.Name))).Where(tree => tree.Kind >= 0).ToList();
        if (known.Count == 0 || read(TreeList) is not { Length: > 4 } list || BitConverter.ToInt32(list) != Trees.Length || read(TreePicture) is not { } picture)
        {
            yield break;
        }

        var name = world.ToLowerInvariant();
        yield return ($"{MeshesOf(world)}trees/{name}.lst", list);
        yield return (TreePictureOf(world), picture);
        foreach (var tile in known.GroupBy(tree => TileOf(tree.Tree.X, tree.Tree.Y)))
        {
            using var data = new MemoryStream();
            using var writer = new BinaryWriter(data);
            var kinds = tile.GroupBy(tree => tree.Kind).OrderBy(kind => kind.Key).ToList();
            writer.Write(kinds.Count);
            foreach (var kind in kinds)
            {
                writer.Write(kind.Key);
                writer.Write(kind.Count());
                foreach (var (tree, _) in kind)
                {
                    writer.Write(Floats(tree.X, tree.Y, tree.Z, tree.Turn, tree.Scale));
                    // Den Platz des Plugins kennt erst das Spiel, er bleibt frei.
                    writer.Write(tree.Id & 0xFF_FFFF);
                    writer.Write(0L);
                }
            }

            yield return ($"{MeshesOf(world)}trees/{name}.{Levels[0]}.{tile.Key.X}.{tile.Key.Y}.btt", data.ToArray());
        }
    }

    /// <summary>Wo die Fernsicht beginnt und wie viele Zellen sie auf jeder Seite hat. Die Welt liegt in der Mitte und beginnt am Rand einer Kachel.</summary>
    private (int West, int South, int Stride) Area()
    {
        var stride = Levels[^1] * 2;
        while (stride < Math.Max(cells.X, cells.Y) + 2 * Beyond)
        {
            stride *= 2;
        }

        return (first.X - (stride - cells.X) / 2 / 4 * 4, first.Y - (stride - cells.Y) / 2 / 4 * 4, stride);
    }

    public IEnumerable<(string File, byte[] Data)> Build()
    {
        var (west, south, stride) = Area();
        yield return (SettingsOf(world), [.. BitConverter.GetBytes((short)west), .. BitConverter.GetBytes((short)south),
            .. BitConverter.GetBytes(stride), .. BitConverter.GetBytes(Levels[0]), .. BitConverter.GetBytes(Levels[^1])]);
        foreach (var level in Levels)
        {
            for (var y = south; y < south + stride; y += level)
            {
                for (var x = west; x < west + stride; x += level)
                {
                    var away = Math.Max(Math.Max(first.X - (x + level), x - (first.X + cells.X)), Math.Max(first.Y - (y + level), y - (first.Y + cells.Y)));
                    if (level == Levels[0] && away >= FineBeyond)
                    {
                        continue;
                    }

                    foreach (var file in Tile(level, x, y, isInside: away < 0))
                    {
                        yield return file;
                    }
                }
            }
        }
    }

    private IEnumerable<(string, byte[])> Tile(int level, int cellX, int cellY, bool isInside)
    {
        var (left, low) = ((cellX - first.X) * CellSide, (cellY - first.Y) * CellSide);
        // Hinter dem Rand sieht alles gleich aus, dafür reicht eine Textur für alle.
        var name = $"{textures}{world.ToLowerInvariant()}{(isInside ? $".{level}.{cellX}.{cellY}" : "")}";
        if (isInside || _plain.Add(name))
        {
            foreach (var file in Pictures(name, left, low, level * CellSide / TextureSide, isInside ? TextureSide : 4))
            {
                yield return file;
            }
        }

        yield return ($"{MeshesOf(world)}{world.ToLowerInvariant()}.{level}.{cellX}.{cellY}.btr", Model(level, left, low, name.Replace('/', '\\')));
    }

    private IEnumerable<(string, byte[])> Pictures(string name, int left, int low, int step, int side)
    {
        var (colors, normals) = (new byte[side * side * 4], new byte[side * side * 4]);
        for (var at = 0; at < side * side; at++)
        {
            // Bilder beginnen oben, das Land im Süden.
            var (x, y) = (left + at % side * step + step / 2, low + (side - 1 - at / side) * step + step / 2);
            var (red, green, blue) = color(x, y);
            (colors[at * 4], colors[at * 4 + 1], colors[at * 4 + 2], colors[at * 4 + 3]) = (blue, green, red, 255);
            // Hier steht Grün für oben, anders als bei Texturen von Gegenständen.
            var up = normal(x, y);
            static byte Shade(float value) => (byte)MathF.Round(127.5f + value * 127.5f);
            (normals[at * 4], normals[at * 4 + 1], normals[at * 4 + 2], normals[at * 4 + 3]) = (Shade(up.Y), Shade(up.Z), Shade(up.X), 255);
        }

        yield return (name + ".dds", ImageTexture.Write(colors, side, side));
        yield return (name + "_n.dds", ImageTexture.Write(normals, side, side));
    }

    private byte[] Model(int level, int left, int low, string texture)
    {
        var step = level * CellSide / Parts;
        var heights = new float[Parts + 1, Parts + 1];
        for (var y = 0; y <= Parts; y++)
        {
            for (var x = 0; x <= Parts; x++)
            {
                heights[x, y] = height(left + x * step, low + y * step);
            }
        }

        var (lowest, highest) = (heights.Cast<float>().Min(), heights.Cast<float>().Max());
        // Ebenes Land braucht keine Zwischenpunkte.
        var parts = lowest == highest ? 1 : Parts;
        var (points, triangles) = (new List<(float X, float Y, float Z)>(), new List<ushort>());
        void Triangle(int a, int b, int c) => triangles.AddRange([(ushort)a, (ushort)b, (ushort)c]);
        for (var y = 0; y <= parts; y++)
        {
            for (var x = 0; x <= parts; x++)
            {
                points.Add((x * Side / parts, y * Side / parts, heights[x * Parts / parts, y * Parts / parts] / level));
                if (x < parts && y < parts)
                {
                    var at = y * (parts + 1) + x;
                    Triangle(at, at + 1, at + parts + 1);
                    Triangle(at + 1, at + parts + 2, at + parts + 1);
                }
            }
        }

        // Einmal gegen den Uhrzeigersinn um die Kachel.
        int At(int x, int y) => y * (parts + 1) + x;
        var edge = Enumerable.Range(0, parts).Select(i => At(i, 0)).Concat(Enumerable.Range(0, parts).Select(i => At(parts, i)))
            .Concat(Enumerable.Range(0, parts).Select(i => At(parts - i, parts))).Concat(Enumerable.Range(0, parts).Select(i => At(0, parts - i))).ToList();
        var hem = points.Count;
        points.AddRange(edge.Select(at => points[at] with { Z = points[at].Z - Hem }).ToList());
        for (var i = 0; i < edge.Count; i++)
        {
            var next = (i + 1) % edge.Count;
            Triangle(hem + i, hem + next, edge[i]);
            Triangle(hem + next, edge[next], edge[i]);
        }

        var hasWater = water is { } sea && lowest < sea;
        var nif = NifFile.Create(NifFile.SpecialStream, "chunk", "land", "WATER");
        nif.Add("BSMultiBoundNode", Node(0, hasWater ? [1, 4] : [1], hasWater ? 8 : 4));
        nif.Add("BSTriShape", Shape(1, level, WithTexture, points, triangles, shader: 2, [0, 0, 0, 0]));
        nif.Add("BSLightingShaderProperty", Convert.FromHexString("12000000ffffffff00000000ffffffff001040800300000000000000000000000000803f0000803f03000000" +
            "0000000000000000000000000000803f000000000000803f000000000000803f0000803f0000803f0000803f0000803f0000000000000000"));
        nif.Add("BSShaderTextureSet", TextureSet($"Data\\{texture}.dds", $"Data\\{texture}_n.dds"));
        if (hasWater)
        {
            AddWater(nif, level, (float)water!);
            highest = Math.Max(highest, water.Value);
        }

        AddBounds(nif, level, lowest - Hem * level, highest);
        return nif.Write();
    }

    private static void AddWater(NifFile nif, int level, float sea)
    {
        // Eine Fläche je Zelle. In der feinsten Stufe blendet Skyrim die Zellen aus, die gerade ganz geladen sind.
        var size = Side / level;
        var (points, triangles, segments) = (new List<(float, float, float)>(), new List<ushort>(), new List<byte>());
        for (var cell = 0; cell < level * level; cell++)
        {
            var (x, y, z, at) = (cell / level * size, cell % level * size, sea / level, points.Count);
            points.AddRange([(x, y, z), (x + size, y, z), (x, y + size, z), (x + size, y + size, z)]);
            segments.AddRange([0, .. BitConverter.GetBytes(triangles.Count), .. BitConverter.GetBytes(2)]);
            triangles.AddRange(new[] { 0, 1, 2, 1, 3, 2 }.Select(corner => (ushort)(at + corner)));
        }

        nif.Add("BSMultiBoundNode", Node(2, [5], 6));
        var isFinest = level == Levels[0];
        nif.Add(isFinest ? "BSSubIndexTriShape" : "BSTriShape",
            Shape(-1, level, OnlyPlaces, points, triangles, shader: -1, isFinest ? [0, 0, 0, 0, .. BitConverter.GetBytes(level * level), .. segments] : [0, 0, 0, 0]));
        AddBounds(nif, level, sea, sea);
    }

    private static void AddBounds(NifFile nif, int level, float low, float high)
    {
        nif.Add("BSMultiBound", BitConverter.GetBytes(nif.Blocks.Count + 1));
        var half = Side * level / 2;
        nif.Add("BSMultiBoundAABB", Floats(half, half, (low + high) / 2, half, half, (high - low) / 2));
    }

    private static byte[] Floats(params float[] values) => values.SelectMany(BitConverter.GetBytes).ToArray();

    /// <summary>Was jedes sichtbare Teil hat: Name, Lage, Größe.</summary>
    private static byte[] Head(int name, float scale) => [.. BitConverter.GetBytes(name), .. new byte[4], .. BitConverter.GetBytes(-1), .. BitConverter.GetBytes(0xE),
        .. Floats(0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, scale), .. BitConverter.GetBytes(-1)];

    private static byte[] Node(int name, int[] children, int bounds) => [.. Head(name, 1), .. BitConverter.GetBytes(children.Length), .. children.SelectMany(BitConverter.GetBytes),
        .. new byte[4], .. BitConverter.GetBytes(bounds), .. BitConverter.GetBytes(1)];

    private static byte[] Shape(int name, int level, ulong layout, List<(float X, float Y, float Z)> points, List<ushort> triangles, int shader, byte[] rest)
    {
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        var (low, high) = (points.Min(point => point.Z), points.Max(point => point.Z));
        var size = (int)(layout & 15) * 4;
        writer.Write(Head(name, level));
        writer.Write(Floats(Side / 2, Side / 2, (low + high) / 2, MathF.Sqrt(Side * Side / 2 + (high - low) * (high - low) / 4)));
        writer.Write(-1);
        writer.Write(shader);
        writer.Write(-1);
        writer.Write(layout);
        writer.Write((ushort)(triangles.Count / 3));
        writer.Write((ushort)points.Count);
        writer.Write(points.Count * size + triangles.Count * 2);
        foreach (var (x, y, z) in points)
        {
            writer.Write(Floats(x, y, z, 0));
            if (layout == WithTexture)
            {
                writer.Write((Half)(x / Side));
                writer.Write((Half)(1 - y / Side));
            }
        }

        triangles.ForEach(writer.Write);
        writer.Write(rest);
        writer.Flush();
        return data.ToArray();
    }

    private static byte[] TextureSet(params string[] files)
    {
        const int slots = 9;
        return [.. BitConverter.GetBytes(slots), .. files.SelectMany(file => (byte[])[.. BitConverter.GetBytes(file.Length), .. Encoding.Latin1.GetBytes(file)]), .. new byte[(slots - files.Length) * 4]];
    }
}
