using System.Globalization;
using System.Numerics;
using System.Text;

namespace NordCore.Core;

/// <summary>
/// Ein Modell im einfachen OBJ-Format, das jedes 3D-Programm schreibt. Y zeigt darin nach oben. Farben und Materialien daraus zählen nicht,
/// die Textur nennt die items.json.
/// </summary>
/// <param name="Normals">Null, wenn die Datei keine enthält.</param>
/// <param name="Parts">Die Ausdehnung jedes Objekts in der Datei, daraus entstehen die Flächen zum Anstoßen.</param>
internal sealed record ObjModel(Vector3[] Points, Vector2[] Uvs, Vector3[]? Normals, ushort[] Triangles, IReadOnlyList<(Vector3 Min, Vector3 Max)> Parts)
{
    private const int LargestCount = ushort.MaxValue;

    /// <exception cref="InvalidDataException">Die Meldung nennt den Grund, wenn möglich mit Zeile.</exception>
    public static ObjModel Read(byte[] file)
    {
        var (positions, uvs, normals) = (new List<Vector3>(), new List<Vector2>(), new List<Vector3>());
        var known = new Dictionary<(int, int, int), ushort>();
        var corners = new List<(int Point, int Uv, int Normal)>();
        var triangles = new List<ushort>();
        var parts = new List<(Vector3 Min, Vector3 Max)>();
        var newPart = true;
        using var reader = new StreamReader(new MemoryStream(file), Encoding.UTF8);
        var number = 0;
        while (reader.ReadLine() is { } line)
        {
            number++;
            var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            try
            {
                switch (words.FirstOrDefault())
                {
                    case "v":
                        positions.Add(new(Real(words[1]), Real(words[2]), Real(words[3])));
                        break;
                    case "vt":
                        // In OBJ zählt V von unten, in Skyrim von oben.
                        uvs.Add(new(Real(words[1]), 1 - Real(words[2])));
                        break;
                    case "vn":
                        normals.Add(new(Real(words[1]), Real(words[2]), Real(words[3])));
                        break;
                    case "o":
                        newPart = true;
                        break;
                    case "f":
                        AddFace(words[1..]);
                        break;
                }
            }
            catch (Exception e) when (e is FormatException or IndexOutOfRangeException or ArgumentException or OverflowException)
            {
                throw new InvalidDataException($"Zeile {number} ist nicht lesbar: {line.Trim()}");
            }
        }

        if (triangles.Count == 0)
        {
            throw new InvalidDataException("Darin sind keine Flächen. Exportiere das Modell noch einmal als OBJ.");
        }

        if (triangles.Count / 3 > LargestCount)
        {
            throw TooLarge();
        }

        var normalOf = corners.TrueForAll(corner => corner.Normal >= 0)
            ? corners.Select(corner => normals[corner.Normal] is var normal && normal.LengthSquared() > 1e-12f ? Vector3.Normalize(normal) : Vector3.UnitY).ToArray() : null;
        return new ObjModel(corners.Select(corner => positions[corner.Point]).ToArray(), corners.Select(corner => corner.Uv < 0 ? default : uvs[corner.Uv]).ToArray(),
            normalOf, [.. triangles], parts);

        static float Real(string text) => float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture) is var value && float.IsFinite(value) ? value : throw new FormatException();

        static InvalidDataException TooLarge() => new($"Das Modell ist zu groß, höchstens {LargestCount} Punkte und Dreiecke gehen. Vereinfache es im 3D-Programm.");

        // Minus zählt vom Ende der bisherigen Liste.
        static int Index(string text, int count)
        {
            var index = int.Parse(text, CultureInfo.InvariantCulture);
            index = index < 0 ? count + index : index - 1;
            return index >= 0 && index < count ? index : throw new FormatException();
        }

        void AddFace(string[] face)
        {
            if (face.Length < 3)
            {
                throw new FormatException();
            }

            var indices = new ushort[face.Length];
            for (var i = 0; i < face.Length; i++)
            {
                var part = face[i].Split('/');
                var corner = (Index(part[0], positions.Count), part.Length > 1 && part[1].Length > 0 ? Index(part[1], uvs.Count) : -1,
                    part.Length > 2 && part[2].Length > 0 ? Index(part[2], normals.Count) : -1);
                if (!known.TryGetValue(corner, out indices[i]))
                {
                    if (corners.Count >= LargestCount)
                    {
                        throw TooLarge();
                    }

                    known[corner] = indices[i] = (ushort)corners.Count;
                    corners.Add(corner);
                }

                var point = positions[corner.Item1];
                if (newPart)
                {
                    parts.Add((point, point));
                    newPart = false;
                }

                parts[^1] = (Vector3.Min(parts[^1].Min, point), Vector3.Max(parts[^1].Max, point));
            }

            for (var i = 2; i < indices.Length; i++)
            {
                triangles.AddRange([indices[0], indices[i - 1], indices[i]]);
            }
        }
    }
}
