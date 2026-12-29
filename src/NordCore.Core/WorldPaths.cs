namespace NordCore.Core;

/// <summary>
/// Wo Figuren in einer eigenen Welt laufen können (Navmesh). Ein Raster über das ganze Land, je Feld zwei Dreiecke. Es fehlen Felder an steilen
/// Hängen, im tiefen Wasser und dort, wo etwas Großes steht. Skyrim speichert die Wege für jede Zelle einzeln.
/// </summary>
/// <param name="cells">Wie viele Zellen die Welt hat.</param>
/// <param name="height">Die Höhe an einem Punkt im Gelände.</param>
/// <param name="idOf">Die Nummer der Wege in einer Zelle. Zellen zählen hier ab der südwestlichen.</param>
internal sealed class WorldPaths((int X, int Y) cells, float? water, Func<int, int, float> height, Func<int, int, uint> idOf)
{
    /// <summary>So viele Punkte im Gelände ist ein Feld breit.</summary>
    public const int Field = 2;

    /// <summary>So viele Felder hat eine Zelle auf jeder Seite.</summary>
    private const int Side = 32 / Field;
    private const float Size = Field * CustomWorlds.Step;
    /// <summary>So viel darf es in einem Feld höchstens nach oben oder unten gehen, etwa 40 Grad.</summary>
    private const float Steepest = Size * 1.2f;
    private const float Deepest = 300;
    private const uint Version = 12, Magic = 0xA5E9A03C;
    private const ushort InWater = 0x200, Found = 0x800;
    /// <summary>In so viele Kästchen ist eine Zelle für die Suche geteilt, je Seite.</summary>
    private const int Search = 8;

    private readonly bool[] _open = Open(cells, water, height);
    private readonly int _width = cells.X * Side;

    private static bool[] Open((int X, int Y) cells, float? water, Func<int, int, float> height)
    {
        var width = cells.X * Side;
        var open = new bool[width * cells.Y * Side];
        for (var at = 0; at < open.Length; at++)
        {
            var (x, y) = (at % width * Field, at / width * Field);
            float[] corners = [height(x, y), height(x + Field, y), height(x, y + Field), height(x + Field, y + Field)];
            open[at] = corners.Max() - corners.Min() <= Steepest && !(corners.Min() < water - Deepest);
        }

        return open;
    }

    /// <summary>Hier steht etwas im Weg. Der Punkt ist im Gelände gezählt.</summary>
    public void Block(double x, double y)
    {
        var (fieldX, fieldY) = ((int)Math.Floor(x / Field), (int)Math.Floor(y / Field));
        if (fieldX >= 0 && fieldX < _width && fieldY >= 0 && fieldY * _width + fieldX < _open.Length)
        {
            _open[fieldY * _width + fieldX] = false;
        }
    }

    private bool IsOpen(int x, int y) => x >= 0 && y >= 0 && x < _width && y * _width + x < _open.Length && _open[y * _width + x];

    /// <summary>Das wievielte Dreieck seiner Zelle das untere eines Feldes ist. Das obere folgt gleich danach.</summary>
    private int NumberOf(int x, int y)
    {
        var (left, low, number) = (x / Side * Side, y / Side * Side, 0);
        for (var at = 0; at < y % Side * Side + x % Side; at++)
        {
            number += IsOpen(left + at % Side, low + at / Side) ? 2 : 0;
        }

        return number;
    }

    /// <summary>Die Wege einer Zelle und ihr Eintrag im Verzeichnis aller Wege. Null, wenn man dort nirgends laufen kann.</summary>
    public (byte[] Mesh, byte[] Entry)? Build(int cellX, int cellY, uint world, (int X, int Y) first)
    {
        var (left, low) = (cellX * Side, cellY * Side);
        var fields = (from y in Enumerable.Range(low, Side) from x in Enumerable.Range(left, Side) where IsOpen(x, y) select (X: x, Y: y)).ToList();
        if (fields.Count == 0)
        {
            return null;
        }

        var numbers = fields.Index().ToDictionary(field => field.Item, field => field.Index * 2);
        var (points, places) = (new List<(float X, float Y, float Z)>(), new Dictionary<(int, int), ushort>());
        ushort Point(int x, int y)
        {
            if (!places.TryGetValue((x, y), out var number))
            {
                places[(x, y)] = number = (ushort)points.Count;
                points.Add((x * Size + first.X * Side * Size, y * Size + first.Y * Side * Size, height(x * Field, y * Field)));
            }

            return number;
        }

        var (triangles, outside, neighbors) = (new List<(ushort[] Corners, short[] Next, ushort Flags)>(), new List<(uint Mesh, short Triangle)>(), new SortedSet<uint>());
        void Add(int x, int y, ushort[] corners, (int X, int Y, int Upper)[] next)
        {
            var under = corners.Min(corner => points[corner].Z) < water;
            var (links, flags) = (new short[3], (ushort)(Found | (under ? InWater : 0)));
            foreach (var (edge, (nextX, nextY, upper)) in next.Index())
            {
                if (!IsOpen(nextX, nextY))
                {
                    links[edge] = -1;
                }
                else if (numbers.TryGetValue((nextX, nextY), out var number))
                {
                    links[edge] = (short)(number + upper);
                }
                else
                {
                    // Hinter dieser Kante geht es in der nächsten Zelle weiter.
                    var mesh = idOf(nextX / Side, nextY / Side);
                    neighbors.Add(mesh);
                    (links[edge], flags) = ((short)outside.Count, (ushort)(flags | 1 << edge));
                    outside.Add((mesh, (short)(NumberOf(nextX, nextY) + upper)));
                }
            }

            triangles.Add((corners, links, flags));
        }

        foreach (var (x, y) in fields)
        {
            var (a, b, c, d) = (Point(x, y), Point(x + 1, y), Point(x + 1, y + 1), Point(x, y + 1));
            Add(x, y, [a, b, d], [(x, y - 1, 1), (x, y, 1), (x - 1, y, 1)]);
            Add(x, y, [b, c, d], [(x + 1, y, 0), (x, y + 1, 0), (x, y, 0)]);
        }

        var (lowX, lowY, lowZ) = (points.Min(point => point.X), points.Min(point => point.Y), points.Min(point => point.Z));
        var (highX, highY, highZ) = (points.Max(point => point.X), points.Max(point => point.Y), points.Max(point => point.Z));
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        void Place()
        {
            writer.Write(Magic);
            writer.Write(world);
            writer.Write((short)(cellY + first.Y));
            writer.Write((short)(cellX + first.X));
        }

        writer.Write(Version);
        Place();
        writer.Write(points.Count);
        points.ForEach(point => Write(writer, point.X, point.Y, point.Z));
        writer.Write(triangles.Count);
        foreach (var (corners, next, flags) in triangles)
        {
            Array.ForEach(corners, writer.Write);
            Array.ForEach(next, writer.Write);
            writer.Write(flags);
            writer.Write((ushort)0);
        }

        writer.Write(outside.Count);
        foreach (var (mesh, triangle) in outside)
        {
            writer.Write(0);
            writer.Write(mesh);
            writer.Write(triangle);
        }

        // Weder Türen noch Deckung.
        writer.Write(0);
        writer.Write(0);
        writer.Write(Search);
        var (width, depth) = ((highX - lowX) / Search, (highY - lowY) / Search);
        Write(writer, width, depth, lowX, lowY, lowZ, highX, highY, highZ);
        for (var at = 0; at < Search * Search; at++)
        {
            var (x, y) = (lowX + at % Search * width, lowY + at / Search * depth);
            var inside = triangles.Index().Where(triangle => triangle.Item.Corners.Max(corner => points[corner].X) >= x && triangle.Item.Corners.Min(corner => points[corner].X) <= x + width
                && triangle.Item.Corners.Max(corner => points[corner].Y) >= y && triangle.Item.Corners.Min(corner => points[corner].Y) <= y + depth).Select(triangle => (ushort)triangle.Index).ToList();
            writer.Write(inside.Count);
            inside.ForEach(writer.Write);
        }

        var built = data.ToArray();
        data.SetLength(0);
        writer.Write(idOf(cellX, cellY));
        writer.Write(0);
        Write(writer, (lowX + highX) / 2, (lowY + highY) / 2, (lowZ + highZ) / 2, 0);
        writer.Write(neighbors.Count);
        foreach (var neighbor in neighbors)
        {
            writer.Write(neighbor);
        }

        // Keine bevorzugten Übergänge, keine Türen, keine Insel.
        writer.Write(0);
        writer.Write(0);
        writer.Write((byte)0);
        Place();
        return (built, data.ToArray());
    }

    private static void Write(BinaryWriter writer, params float[] values) => Array.ForEach(values, writer.Write);

    /// <summary>Das Verzeichnis aller Wege. Skyrim legt die Verzeichnisse aller Plugins zusammen.</summary>
    public static byte[] Group(IEnumerable<byte[]> entries)
    {
        const uint directory = 0x12FB4;
        var record = CustomItems.Record("NAVI", directory, 44, [("NVER", BitConverter.GetBytes(Version)), .. entries.Select(entry => ("NVMI", entry))]);
        return [.. "GRUP"u8, .. BitConverter.GetBytes(24 + record.Length), .. "NAVI"u8, .. new byte[12], .. record];
    }
}
