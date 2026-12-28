using System.Numerics;
using System.Text;

namespace NordCore.Core;

/// <summary>
/// Rechnet Modelle aus dem Skyrim von 2011 (LE) in das Format der Special Edition um. Dort liegen Punkte, Normalen und
/// Gewichte je Punkt gebündelt vor, bei Modellen mit Knochen in der NiSkinPartition. Alles andere ist in beiden gleich
/// und bleibt Byte für Byte erhalten. Aufbau nach dem NIF-Format von NifTools, geprüft an Skyrims eigenen Modellen.
/// </summary>
internal static class LegacyMesh
{
    private const string HeaderLine = "Gamebryo File Format, Version 20.2.0.7\n";
    private const uint LegacyStream = 83;
    private const uint SpecialStream = 100;
    private const int BonesPerVertex = 4;

    private const uint ShaderSkinned = 0x2;
    private const uint ShaderVertexAlpha = 0x8;
    private const uint ShaderParallax = 0x800;
    private const uint ShaderModelSpaceNormals = 0x1000;
    private const uint ShaderVertexColors = 0x20;
    private const uint ParallaxType = 3;
    private const uint FaceType = 4;
    private const uint HairType = 6;

    // Attribute im VertexDesc.
    private const ulong HasPosition = 1, HasUv = 2, HasNormal = 8, HasTangent = 0x10, HasColor = 0x20, HasSkin = 0x40;

    private sealed class Block(string type, byte[] data)
    {
        public string Type { get; set; } = type;

        public byte[] Data { get; set; } = data;
    }

    private sealed class Geometry
    {
        public required Vector3[] Positions { get; init; }
        public Vector3[]? Normals { get; set; }
        public Vector3[]? Tangents { get; set; }
        public Vector3[]? Bitangents { get; set; }
        public Vector4[]? Colors { get; set; }
        public Vector2[]? Uvs { get; init; }
        public required Vector4 Bounds { get; init; }
        public required ushort[] Triangles { get; init; }
        public ushort[]? Bones { get; set; }
        public float[]? Weights { get; set; }
    }

    private sealed record Partition(ushort[] Bones, ushort[] Map, float[] Weights, byte[] Indices, ushort[] Triangles, byte Lod, byte Shared);

    public static bool IsLegacy(ReadOnlySpan<byte> file)
    {
        // Kopfzeile, Version, Byte-Folge, Nutzerversion, Anzahl der Blöcke, dann die Fassung von Bethesda.
        var stream = HeaderLine.Length + 13;
        return file.Length > stream + 4 && file.StartsWith(Encoding.ASCII.GetBytes(HeaderLine))
            && BitConverter.ToUInt32(file[stream..]) == LegacyStream;
    }

    /// <exception cref="InvalidDataException">Das Modell enthält etwas, das sich so nicht umrechnen lässt, oder ist beschädigt.</exception>
    public static byte[] Convert(byte[] file)
    {
        using var reader = new BinaryReader(new MemoryStream(file), Encoding.Latin1);
        try
        {
            return Convert(reader);
        }
        catch (Exception e) when (e is EndOfStreamException or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException("Das Modell ist beschädigt.", e);
        }
    }

    private static byte[] Convert(BinaryReader reader)
    {
        reader.ReadBytes(HeaderLine.Length);
        var version = reader.ReadBytes(9);
        var count = reader.ReadInt32();
        reader.ReadUInt32();
        var export = Enumerable.Range(0, 3).Select(_ => reader.ReadBytes(reader.ReadByte())).ToList();
        var types = Enumerable.Range(0, reader.ReadUInt16()).Select(_ => ReadText(reader)).ToList();
        var indices = ReadShorts(reader, count);
        var sizes = Enumerable.Range(0, count).Select(_ => reader.ReadInt32()).ToList();
        var stringCount = reader.ReadInt32();
        reader.ReadInt32();
        var strings = Enumerable.Range(0, stringCount).Select(_ => ReadText(reader)).ToList();
        var groups = Enumerable.Range(0, reader.ReadInt32()).Select(_ => reader.ReadUInt32()).ToList();
        // Das oberste Bit kennzeichnet nur Daten für PhysX.
        var blocks = sizes.Select((size, i) => new Block(types[indices[i] & 0x7FFF], ReadExactly(reader, size))).ToList();
        var footer = reader.ReadBytes((int)(reader.BaseStream.Length - reader.BaseStream.Position));
        // Am Ende stehen die Wurzeln: Anzahl und je eine Nummer.
        if (footer.Length < 4 || (footer.Length - 4) / 4 < BitConverter.ToInt32(footer))
        {
            throw new EndOfStreamException();
        }

        ConvertBlocks(blocks, strings);

        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output, Encoding.Latin1);
        writer.Write(Encoding.ASCII.GetBytes(HeaderLine));
        writer.Write(version);
        writer.Write(count);
        writer.Write(SpecialStream);
        foreach (var text in export)
        {
            writer.Write((byte)text.Length);
            writer.Write(text);
        }

        var names = blocks.Select(block => block.Type).Distinct().ToList();
        writer.Write((ushort)names.Count);
        names.ForEach(name => WriteText(writer, name));
        blocks.ForEach(block => writer.Write((ushort)names.IndexOf(block.Type)));
        blocks.ForEach(block => writer.Write(block.Data.Length));
        writer.Write(strings.Count);
        writer.Write(strings.Select(text => text.Length).DefaultIfEmpty().Max());
        strings.ForEach(text => WriteText(writer, text));
        writer.Write(groups.Count);
        groups.ForEach(writer.Write);
        blocks.ForEach(block => writer.Write(block.Data));
        writer.Write(footer);
        return output.ToArray();
    }

    private static void ConvertBlocks(List<Block> blocks, List<string> strings)
    {
        if (blocks.FirstOrDefault(block => block.Type.Contains("Particle") || block.Type.Contains("PSysData") || block.Type.Contains("StripPSys")) is not null)
        {
            throw new InvalidDataException("Es enthält Partikel, etwa Rauch oder Funken.");
        }

        if (blocks.FirstOrDefault(block => block.Type is "BSSegmentedTriShape" or "NiGeomMorpherController") is { } special)
        {
            throw new InvalidDataException($"Es enthält eine besondere Form ({special.Type}).");
        }

        var kept = blocks.Where(block => block.Type == "BSLODTriShape").Select(block => ReadShape(block.Data).Data).ToHashSet();
        var used = new Dictionary<int, int>();
        foreach (var (index, block) in blocks.Index().Where(item => item.Item.Type is "NiTriShape" or "NiTriStrips").ToList())
        {
            var shape = ReadShape(block.Data);
            if (shape.Data < 0)
            {
                throw new InvalidDataException("Eine Form darin hat keine Punkte.");
            }

            var first = used.TryAdd(shape.Data, index);
            var data = blocks[shape.Data];
            // Zwei Formen können sich Punkte teilen. Ersetzt werden sie erst am Ende.
            var geometry = ReadGeometry(data);
            List<Partition>? partitions = null;
            if (shape.Skin >= 0)
            {
                partitions = ReadSkin(blocks, shape.Skin, geometry);
            }

            FixShader(blocks, shape.Shader, geometry);
            var layout = LayoutOf(geometry);
            if (partitions is not null)
            {
                var partition = BitConverter.ToInt32(blocks[shape.Skin].Data, 4);
                blocks[partition] = new Block("NiSkinPartition", WritePartitions(partitions, geometry, layout));
            }

            var extra = first && !kept.Contains(shape.Data) ? shape.Data : -1;
            blocks[index] = new Block("BSTriShape", WriteShape(block.Data, shape, geometry, layout, partitions is not null, extra));
        }

        ReplaceData(blocks, strings, used.Keys.Except(kept));
    }

    // Die alten Punktdaten sind jetzt überflüssig. Fielen die Blöcke weg, verschöben sich alle Verweise in der Datei,
    // auch in Blöcken, die NordCore nicht kennt. Deshalb tritt eine kleine, gültige Zusatzangabe an ihre Stelle.
    private static void ReplaceData(List<Block> blocks, List<string> strings, IEnumerable<int> unused)
    {
        const string Name = "NordCore";
        foreach (var index in unused.ToList())
        {
            if (!strings.Contains(Name))
            {
                strings.Add(Name);
            }

            blocks[index] = new Block("NiIntegerExtraData", [.. BitConverter.GetBytes(strings.IndexOf(Name)), 0, 0, 0, 0]);
        }
    }

    /// <param name="ObjectEnd">Bis hier ist der Block in beiden Formaten gleich.</param>
    private sealed record Shape(int ExtraCount, int ObjectEnd, int Data, int Skin, int Shader, int Alpha);

    private static Shape ReadShape(byte[] block)
    {
        using var reader = new BinaryReader(new MemoryStream(block));
        reader.ReadInt32();
        var extra = reader.ReadInt32();
        // Zusatzangaben, Controller, Schalter, Lage (12), Drehung (36), Größe, Kollision.
        Skip(reader, checked(extra * 4) + 4 + 4 + 12 + 36 + 4 + 4);
        var end = (int)reader.BaseStream.Position;
        var (data, skin) = (reader.ReadInt32(), reader.ReadInt32());
        var materials = reader.ReadInt32();
        Skip(reader, checked(materials * 8) + 4 + 1);
        return new Shape(extra, end, data, skin, reader.ReadInt32(), reader.ReadInt32());
    }

    private static Geometry ReadGeometry(Block block)
    {
        using var reader = new BinaryReader(new MemoryStream(block.Data));
        reader.ReadInt32();
        var count = reader.ReadUInt16();
        reader.ReadUInt16();
        if (reader.ReadByte() == 0 || count == 0)
        {
            throw new InvalidDataException("Eine Form darin hat keine Punkte.");
        }

        var positions = ReadVectors(reader, count);
        var flags = reader.ReadUInt16();
        reader.ReadUInt32();
        Vector3[]? normals = null, tangents = null, bitangents = null;
        if (reader.ReadByte() != 0)
        {
            normals = ReadVectors(reader, count);
            if ((flags & 0x1000) != 0)
            {
                tangents = ReadVectors(reader, count);
                bitangents = ReadVectors(reader, count);
            }
        }

        var bounds = ReadVector4(reader);
        var colors = reader.ReadByte() == 0 ? null : Enumerable.Range(0, count).Select(_ => ReadVector4(reader)).ToArray();
        var uvs = (flags & 1) == 0 ? null : Enumerable.Range(0, count).Select(_ => new Vector2(reader.ReadSingle(), reader.ReadSingle())).ToArray();
        reader.ReadUInt16();
        reader.ReadInt32();
        var triangleCount = reader.ReadUInt16();
        ushort[] triangles;
        if (block.Type == "NiTriShapeData")
        {
            reader.ReadInt32();
            triangles = reader.ReadByte() == 0 ? [] : ReadShorts(reader, triangleCount * 3);
        }
        else if (block.Type == "NiTriStripsData")
        {
            var lengths = ReadShorts(reader, reader.ReadUInt16());
            triangles = reader.ReadByte() == 0 ? [] : ReadStrips(reader, lengths);
        }
        else
        {
            throw new InvalidDataException($"Es enthält eine besondere Form ({block.Type}).");
        }

        if (triangles.Any(index => index >= count))
        {
            throw new InvalidDataException("Das Modell ist beschädigt.");
        }

        return new Geometry
        {
            Positions = positions, Normals = normals, Tangents = tangents, Bitangents = bitangents,
            Colors = colors, Uvs = uvs, Bounds = bounds, Triangles = triangles,
        };
    }

    private static ushort[] ReadStrips(BinaryReader reader, ushort[] lengths)
    {
        var result = new List<ushort>();
        foreach (var length in lengths)
        {
            var strip = ReadShorts(reader, length);
            for (var i = 2; i < strip.Length; i++)
            {
                // Jedes zweite Dreieck ist andersherum angegeben.
                var (a, b, c) = i % 2 == 0 ? (strip[i - 2], strip[i - 1], strip[i]) : (strip[i - 1], strip[i - 2], strip[i]);
                if (a != b && b != c && a != c)
                {
                    result.AddRange([a, b, c]);
                }
            }
        }

        return [.. result];
    }

    private static List<Partition> ReadSkin(List<Block> blocks, int skin, Geometry geometry)
    {
        using var instance = new BinaryReader(new MemoryStream(blocks[skin].Data));
        var (data, partition) = (instance.ReadInt32(), instance.ReadInt32());
        instance.ReadInt32();
        var bones = instance.ReadInt32();
        if (data < 0 || partition < 0 || blocks[partition].Type != "NiSkinPartition")
        {
            throw new InvalidDataException("Die Knochendaten sind unvollständig.");
        }

        var count = geometry.Positions.Length;
        geometry.Bones = new ushort[count * BonesPerVertex];
        geometry.Weights = new float[count * BonesPerVertex];
        var result = ReadPartitions(blocks[partition].Data);
        foreach (var part in result)
        {
            for (var i = 0; i < part.Map.Length; i++)
            {
                for (var k = 0; k < BonesPerVertex; k++)
                {
                    var bone = part.Weights[i * BonesPerVertex + k] > 0 ? part.Bones[part.Indices[i * BonesPerVertex + k]] : (ushort)0;
                    if (bone >= bones || bone > byte.MaxValue)
                    {
                        throw new InvalidDataException("Es hat zu viele Knochen.");
                    }

                    geometry.Bones[part.Map[i] * BonesPerVertex + k] = bone;
                    geometry.Weights[part.Map[i] * BonesPerVertex + k] = part.Weights[i * BonesPerVertex + k];
                }
            }
        }

        return result;
    }

    private static List<Partition> ReadPartitions(byte[] block)
    {
        using var reader = new BinaryReader(new MemoryStream(block));
        var result = new List<Partition>();
        for (var count = reader.ReadInt32(); count > 0; count--)
        {
            var (vertices, triangles, bones, strips, weights) =
                (reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16());
            var palette = ReadShorts(reader, bones);
            var map = reader.ReadByte() == 0 ? Enumerable.Range(0, vertices).Select(i => (ushort)i).ToArray() : ReadShorts(reader, vertices);
            if (weights > BonesPerVertex || reader.ReadByte() == 0)
            {
                throw new InvalidDataException("Die Knochendaten sind unvollständig.");
            }

            var weight = Pad(Enumerable.Range(0, vertices * weights).Select(_ => reader.ReadSingle()).ToArray(), vertices, weights);
            var lengths = ReadShorts(reader, strips);
            var faces = reader.ReadByte() == 0 ? [] : strips > 0 ? ReadStrips(reader, lengths) : ReadShorts(reader, triangles * 3);
            if (reader.ReadByte() == 0)
            {
                throw new InvalidDataException("Die Knochendaten sind unvollständig.");
            }

            var indices = Pad(ReadExactly(reader, vertices * weights), vertices, weights);
            // LE zählt die Punkte je Abschnitt, SE über das ganze Modell.
            result.Add(new Partition(palette, map, weight, indices, faces.Select(index => map[index]).ToArray(), reader.ReadByte(), reader.ReadByte()));
        }

        return result;
    }

    private static T[] Pad<T>(T[] values, int count, int width)
    {
        var result = new T[count * BonesPerVertex];
        for (var i = 0; i < values.Length; i++)
        {
            result[i / width * BonesPerVertex + i % width] = values[i];
        }

        return result;
    }

    // Die Special Edition nimmt die Angaben im Shader wörtlich. Passen sie nicht zum Modell, wird es schwarz oder unsichtbar.
    private static void FixShader(List<Block> blocks, int shader, Geometry geometry)
    {
        if (shader < 0 || blocks[shader].Type is not ("BSLightingShaderProperty" or "BSEffectShaderProperty"))
        {
            return;
        }

        var block = blocks[shader];
        var data = block.Data.ToArray();
        var lighting = block.Type == "BSLightingShaderProperty";
        var start = lighting ? 4 : 0;
        var flags = start + 12 + 4 * BitConverter.ToInt32(data, start + 4);
        var (first, second) = (BitConverter.ToUInt32(data, flags), BitConverter.ToUInt32(data, flags + 4));
        if (lighting)
        {
            var type = BitConverter.ToUInt32(data);
            if (type is FaceType or HairType)
            {
                throw new InvalidDataException("Es ist ein Gesicht oder eine Frisur.");
            }

            if (type == ParallaxType)
            {
                BitConverter.TryWriteBytes(data, 0u);
                first &= ~ShaderParallax;
            }

            if ((first & ShaderModelSpaceNormals) == 0)
            {
                CompleteNormals(geometry);
            }
            else
            {
                // Haut nimmt die Normalen aus der Textur. Auch Skyrims eigene Modelle lassen sie dann weg.
                (geometry.Normals, geometry.Tangents, geometry.Bitangents) = (null, null, null);
            }

            first = geometry.Bones is null ? first & ~ShaderSkinned : first | ShaderSkinned;
        }

        if ((second & ShaderVertexColors) == 0)
        {
            geometry.Colors = null;
        }

        if (geometry.Colors is null)
        {
            second &= ~ShaderVertexColors;
            first &= ~ShaderVertexAlpha;
        }

        BitConverter.TryWriteBytes(data.AsSpan(flags), first);
        BitConverter.TryWriteBytes(data.AsSpan(flags + 4), second);
        block.Data = data;
    }

    private static void CompleteNormals(Geometry geometry)
    {
        var (points, faces) = (geometry.Positions, geometry.Triangles);
        if (geometry.Normals is null)
        {
            var normals = new Vector3[points.Length];
            for (var i = 0; i < faces.Length; i += 3)
            {
                var normal = Vector3.Cross(points[faces[i + 1]] - points[faces[i]], points[faces[i + 2]] - points[faces[i]]);
                normals[faces[i]] += normal;
                normals[faces[i + 1]] += normal;
                normals[faces[i + 2]] += normal;
            }

            geometry.Normals = normals.Select(normal => Normalize(normal, Vector3.UnitZ)).ToArray();
        }

        if (geometry.Tangents is not null || geometry.Uvs is not { } uvs)
        {
            return;
        }

        var tangents = new Vector3[points.Length];
        var bitangents = new Vector3[points.Length];
        for (var i = 0; i < faces.Length; i += 3)
        {
            var (a, b, c) = (faces[i], faces[i + 1], faces[i + 2]);
            var (edge1, edge2, uv1, uv2) = (points[b] - points[a], points[c] - points[a], uvs[b] - uvs[a], uvs[c] - uvs[a]);
            var sign = uv1.X * uv2.Y - uv2.X * uv1.Y >= 0 ? 1f : -1f;
            var alongU = Normalize((edge1 * uv2.Y - edge2 * uv1.Y) * sign, Vector3.Zero);
            var alongV = Normalize((edge2 * uv1.X - edge1 * uv2.X) * sign, Vector3.Zero);
            foreach (var index in new[] { a, b, c })
            {
                // Bei Bethesda heißt die Richtung von V Tangente und die von U Bitangente.
                tangents[index] += alongV;
                bitangents[index] += alongU;
            }
        }

        for (var i = 0; i < points.Length; i++)
        {
            var normal = geometry.Normals[i];
            var side = Vector3.Cross(normal, MathF.Abs(normal.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
            tangents[i] = Normalize(tangents[i] - normal * Vector3.Dot(normal, tangents[i]), Normalize(side, Vector3.UnitX));
            bitangents[i] = Normalize(bitangents[i] - normal * Vector3.Dot(normal, bitangents[i]), Normalize(Vector3.Cross(normal, tangents[i]), Vector3.UnitY));
        }

        (geometry.Tangents, geometry.Bitangents) = (tangents, bitangents);
    }

    private static Vector3 Normalize(Vector3 value, Vector3 fallback) => value.LengthSquared() > 1e-20f ? Vector3.Normalize(value) : fallback;

    // Die unteren vier Bits nennen die Größe je Punkt in 4-Byte-Schritten, danach folgt, wo jeder Teil beginnt.
    private static ulong LayoutOf(Geometry geometry)
    {
        var (size, attributes, offsets) = (4u, HasPosition, 0UL);
        void Add(bool present, int slot, uint length, ulong attribute)
        {
            if (present)
            {
                offsets |= (ulong)size << (slot * 4);
                attributes |= attribute;
                size += length;
            }
        }

        Add(geometry.Uvs is not null, 2, 1, HasUv);
        Add(geometry.Normals is not null, 4, 1, HasNormal);
        Add(geometry.Tangents is not null, 5, 1, HasTangent);
        Add(geometry.Colors is not null, 6, 1, HasColor);
        Add(geometry.Bones is not null, 7, 3, HasSkin);
        return size | offsets | (attributes << 44);
    }

    private static int SizeOf(ulong layout) => (int)(layout & 0xF) * 4;

    private static void WriteVertices(BinaryWriter writer, Geometry geometry)
    {
        for (var i = 0; i < geometry.Positions.Length; i++)
        {
            var bitangent = geometry.Bitangents?[i] ?? default;
            Write(writer, geometry.Positions[i]);
            writer.Write(bitangent.X);
            if (geometry.Uvs is { } uvs)
            {
                writer.Write((Half)uvs[i].X);
                writer.Write((Half)uvs[i].Y);
            }

            if (geometry.Normals is { } normals)
            {
                WriteDirection(writer, normals[i], bitangent.Y);
            }

            if (geometry.Tangents is { } tangents)
            {
                WriteDirection(writer, tangents[i], bitangent.Z);
            }

            if (geometry.Colors is { } colors)
            {
                foreach (var part in new[] { colors[i].X, colors[i].Y, colors[i].Z, colors[i].W })
                {
                    writer.Write(ToByte(part));
                }
            }

            if (geometry.Bones is { } bones)
            {
                for (var k = 0; k < BonesPerVertex; k++)
                {
                    writer.Write((Half)geometry.Weights![i * BonesPerVertex + k]);
                }

                for (var k = 0; k < BonesPerVertex; k++)
                {
                    writer.Write((byte)bones[i * BonesPerVertex + k]);
                }
            }
        }
    }

    private static void WriteDirection(BinaryWriter writer, Vector3 direction, float last)
    {
        foreach (var part in new[] { direction.X, direction.Y, direction.Z, last })
        {
            writer.Write(ToByte(part * 0.5f + 0.5f));
        }
    }

    private static byte ToByte(float value) => float.IsNaN(value) ? (byte)0 : (byte)MathF.Round(Math.Clamp(value, 0, 1) * 255);

    private static byte[] WritePartitions(List<Partition> partitions, Geometry geometry, ulong layout)
    {
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);
        writer.Write(partitions.Count);
        writer.Write(geometry.Positions.Length * SizeOf(layout));
        writer.Write(SizeOf(layout));
        writer.Write(layout);
        WriteVertices(writer, geometry);
        foreach (var part in partitions)
        {
            writer.Write((ushort)part.Map.Length);
            writer.Write((ushort)(part.Triangles.Length / 3));
            writer.Write((ushort)part.Bones.Length);
            writer.Write((ushort)0);
            writer.Write((ushort)BonesPerVertex);
            WriteShorts(writer, part.Bones);
            writer.Write((byte)1);
            WriteShorts(writer, part.Map);
            writer.Write((byte)1);
            Array.ForEach(part.Weights, writer.Write);
            writer.Write((byte)1);
            WriteShorts(writer, part.Triangles);
            writer.Write((byte)1);
            writer.Write(part.Indices);
            writer.Write(part.Lod);
            writer.Write(part.Shared);
            writer.Write(layout);
            WriteShorts(writer, part.Triangles);
        }

        return output.ToArray();
    }

    private static byte[] WriteShape(byte[] old, Shape shape, Geometry geometry, ulong layout, bool skinned, int extra)
    {
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);
        var list = 8 + 4 * shape.ExtraCount;
        writer.Write(old, 0, 4);
        writer.Write(shape.ExtraCount + (extra < 0 ? 0 : 1));
        writer.Write(old, 8, list - 8);
        if (extra >= 0)
        {
            writer.Write(extra);
        }

        writer.Write(old, list, shape.ObjectEnd - list);
        Write(writer, new Vector3(geometry.Bounds.X, geometry.Bounds.Y, geometry.Bounds.Z));
        writer.Write(geometry.Bounds.W);
        writer.Write(shape.Skin);
        writer.Write(shape.Shader);
        writer.Write(shape.Alpha);
        writer.Write(layout);
        if (skinned)
        {
            // Mit Knochen stehen Punkte und Dreiecke nur in der NiSkinPartition.
            writer.Write(0L);
        }
        else
        {
            writer.Write((ushort)(geometry.Triangles.Length / 3));
            writer.Write((ushort)geometry.Positions.Length);
            writer.Write(geometry.Positions.Length * SizeOf(layout) + geometry.Triangles.Length * 2);
            WriteVertices(writer, geometry);
            WriteShorts(writer, geometry.Triangles);
        }

        // Keine Partikeldaten.
        writer.Write(0);
        return output.ToArray();
    }

    private static void Skip(BinaryReader reader, int count) => ReadExactly(reader, count);

    private static byte[] ReadExactly(BinaryReader reader, int count) =>
        reader.ReadBytes(count) is var bytes && bytes.Length == count ? bytes : throw new EndOfStreamException();

    private static string ReadText(BinaryReader reader) => Encoding.Latin1.GetString(ReadExactly(reader, reader.ReadInt32()));

    private static void WriteText(BinaryWriter writer, string text)
    {
        writer.Write(text.Length);
        writer.Write(Encoding.Latin1.GetBytes(text));
    }

    private static ushort[] ReadShorts(BinaryReader reader, int count)
    {
        var result = new ushort[count];
        Buffer.BlockCopy(ReadExactly(reader, count * 2), 0, result, 0, count * 2);
        return result;
    }

    private static void WriteShorts(BinaryWriter writer, ushort[] values) => Array.ForEach(values, writer.Write);

    private static Vector3[] ReadVectors(BinaryReader reader, int count) =>
        Enumerable.Range(0, count).Select(_ => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle())).ToArray();

    private static Vector4 ReadVector4(BinaryReader reader) => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static void Write(BinaryWriter writer, Vector3 value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
    }
}
