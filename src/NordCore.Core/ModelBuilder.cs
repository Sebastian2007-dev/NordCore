using System.Numerics;

namespace NordCore.Core;

/// <summary>
/// Gibt Modellen aus Skyrim eigene Texturen oder eine eigene Form. Alles Übrige, etwa Befestigung an der Figur, Gewicht und Verhalten,
/// bleibt aus der Vorlage. Der Aufbau ist an Skyrims eigenen Modellen geprüft.
/// </summary>
internal static class ModelBuilder
{
    /// <summary>So viele Einheiten von Skyrim sind eine Einheit der Physik.</summary>
    private const float PhysicsUnit = 69.99125f;
    private const float Skin = 0.0073774f;
    private const uint StoneMaterial = 3741512247;
    private const int MostParts = 32;
    private const uint Hidden = 1;

    private static readonly HashSet<string> Nodes =
        ["NiNode", "BSFadeNode", "BSLeafAnimNode", "BSTreeNode", "BSOrderedNode", "BSMultiBoundNode", "BSBlastNode", "BSDamageStage", "BSValueNode", "BSRangeNode", "BSDebrisNode", "NiSwitchNode", "NiBillboardNode"];

    private static readonly HashSet<string> Shapes =
        ["BSTriShape", "BSDynamicTriShape", "BSSubIndexTriShape", "BSMeshLODTriShape", "BSLODTriShape", "NiTriShape", "NiTriStrips", "NiParticleSystem", "BSStripParticleSystem"];

    /// <summary>Der Teil, mit dem jeder sichtbare Block beginnt: Name, Zusätze, Schalter, Lage und Kollision.</summary>
    private sealed record Part(int Name, int FlagsAt, Matrix4x4 Place, int CollisionAt, int Collision)
    {
        public int End => CollisionAt + 4;
    }

    private static Part ReadPart(byte[] data)
    {
        var flags = 8 + 4 * BitConverter.ToInt32(data, 4) + 4;
        float Real(int index) => BitConverter.ToSingle(data, flags + 4 + 4 * index);
        var size = Real(12);
        // In der Datei steht die Drehung zeilenweise für Spaltenvektoren, .NET rechnet mit Zeilenvektoren.
        var place = new Matrix4x4(
            Real(3) * size, Real(6) * size, Real(9) * size, 0,
            Real(4) * size, Real(7) * size, Real(10) * size, 0,
            Real(5) * size, Real(8) * size, Real(11) * size, 0,
            Real(0), Real(1), Real(2), 1);
        var collision = flags + 4 + 13 * 4;
        return new Part(BitConverter.ToInt32(data), flags, place, collision, BitConverter.ToInt32(data, collision));
    }

    private static IEnumerable<int> Children(byte[] data, Part part) =>
        Enumerable.Range(0, BitConverter.ToInt32(data, part.End)).Select(i => BitConverter.ToInt32(data, part.End + 4 + 4 * i));

    /// <summary>Jeder Knoten und jede Form mit ihrer Lage, gerechnet vom obersten Block aus.</summary>
    private static List<(int Index, Part Part, Matrix4x4 Place)> Walk(NifFile nif)
    {
        var result = new List<(int, Part, Matrix4x4)>();
        var seen = new HashSet<int>();
        void Visit(int index, Matrix4x4 parent)
        {
            if (index < 0 || index >= nif.Blocks.Count || !seen.Add(index) || nif.Blocks[index] is not { } block || !(Nodes.Contains(block.Type) || Shapes.Contains(block.Type)))
            {
                return;
            }

            var part = ReadPart(block.Data);
            var place = index == nif.Root ? Matrix4x4.Identity : part.Place * parent;
            result.Add((index, part, place));
            if (Nodes.Contains(block.Type))
            {
                foreach (var child in Children(block.Data, part))
                {
                    Visit(child, place);
                }
            }
        }

        Visit(nif.Root, Matrix4x4.Identity);
        return result.Count > 0 && Nodes.Contains(nif.Blocks[nif.Root].Type) ? result : throw new InvalidDataException("Die Vorlage hat ein ungewöhnliches Modell.");
    }

    private static T Guard<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or OverflowException or EndOfStreamException)
        {
            throw new InvalidDataException("Das Modell der Vorlage ist nicht lesbar.", e);
        }
    }

    // Scheide und Blut sind eigene Formen im Modell einer Waffe.
    private static bool IsBody(NifFile nif, Part part) => part.Name < 0 || part.Name >= nif.Strings.Count
        || (!nif.Strings[part.Name].StartsWith("Scb", StringComparison.OrdinalIgnoreCase) && !nif.Strings[part.Name].Contains("Blood", StringComparison.OrdinalIgnoreCase)
            && !nif.Strings[part.Name].Contains("EditorMarker", StringComparison.OrdinalIgnoreCase));

    private sealed record Form(Part Part, Matrix4x4 Place, int Shader, int Triangles, List<Vector3> Points);

    private static List<Form> Forms(NifFile nif)
    {
        var result = new List<Form>();
        foreach (var (index, part, place) in Walk(nif).Where(item => nif.Blocks[item.Index].Type is "BSTriShape" or "BSDynamicTriShape" or "BSSubIndexTriShape" or "BSMeshLODTriShape" or "BSLODTriShape"))
        {
            using var reader = new BinaryReader(new MemoryStream(nif.Blocks[index].Data));
            reader.BaseStream.Position = part.End + 16;
            var skin = reader.ReadInt32();
            var shader = reader.ReadInt32();
            reader.ReadInt32();
            var layout = reader.ReadUInt64();
            var (triangles, count) = ((int)reader.ReadUInt16(), (int)reader.ReadUInt16());
            reader.ReadUInt32();
            var points = new List<Vector3>();
            if (skin >= 0 && triangles == 0)
            {
                // Bei Kleidung stehen die Punkte an anderer Stelle. Für die Auswahl der Textur genügt ihre Anzahl.
                var partition = BitConverter.ToInt32(nif.Blocks[skin].Data, 4);
                triangles = partition < 0 || nif.Blocks[partition].Type != "NiSkinPartition" ? 0 : BitConverter.ToInt32(nif.Blocks[partition].Data, 4) / Math.Max(1, BitConverter.ToInt32(nif.Blocks[partition].Data, 8));
            }
            else
            {
                var size = (int)(layout & 0xF) * 4;
                for (var i = 0; i < count; i++)
                {
                    var next = reader.BaseStream.Position + size;
                    points.Add(Vector3.Transform(new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()), place));
                    reader.BaseStream.Position = next;
                }
            }

            result.Add(new Form(part, place, shader, triangles, points));
        }

        return result;
    }

    private static List<string>? TexturesOf(NifFile nif, int shader)
    {
        if (shader < 0 || nif.Blocks[shader].Type != "BSLightingShaderProperty")
        {
            return null;
        }

        var data = nif.Blocks[shader].Data;
        var set = BitConverter.ToInt32(data, 4 + 12 + 4 * BitConverter.ToInt32(data, 8) + 8 + 16);
        return set < 0 || nif.Blocks[set].Type != "BSShaderTextureSet" ? null : ReadSet(nif.Blocks[set].Data);
    }

    private static List<string> ReadSet(byte[] data)
    {
        using var reader = new BinaryReader(new MemoryStream(data));
        return Enumerable.Range(0, reader.ReadInt32()).Select(_ => NifFile.ReadText(reader)).ToList();
    }

    private static byte[] WriteSet(List<string> textures)
    {
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);
        writer.Write(textures.Count);
        textures.ForEach(texture => NifFile.WriteText(writer, texture));
        return output.ToArray();
    }

    private static string NameOf(string texture) => Path.GetFileNameWithoutExtension(texture.Replace('\\', '/').Split('/')[^1]);

    /// <summary>Die Farbtextur, die am meisten vom Modell bedeckt. Haut zählt nicht mit. Null, wenn es keine gibt.</summary>
    public static string? MainTexture(byte[] file) => Guard(() =>
    {
        var nif = NifFile.Read(file);
        return Forms(nif).Where(form => IsBody(nif, form.Part)).Select(form => (form.Triangles, Texture: TexturesOf(nif, form.Shader)?.FirstOrDefault()))
            .Where(form => form.Texture is { Length: > 0 } texture && !texture.Contains("actors\\character", StringComparison.OrdinalIgnoreCase))
            .GroupBy(form => NameOf(form.Texture!), StringComparer.OrdinalIgnoreCase).MaxBy(group => group.Sum(form => form.Triangles))?.Key;
    });

    /// <summary>Die Namen aller Farbtexturen ohne Ordner und Endung.</summary>
    public static IReadOnlyList<string> Textures(byte[] file) => Guard(() => NifFile.Read(file).Blocks.Where(block => block.Type == "BSShaderTextureSet")
        .Select(block => ReadSet(block.Data).FirstOrDefault("")).Where(texture => texture.Length > 0).Select(NameOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList());

    /// <summary>Tauscht Texturen aus. Null, wenn keine davon vorkommt.</summary>
    /// <param name="replace">Name der bisherigen Farbtextur, dazu Pfade unter Data für die neue und die Oberfläche (Normal-Map).</param>
    public static byte[]? Retexture(byte[] file, IReadOnlyDictionary<string, (string Color, string? Normal)> replace) => Guard(() =>
    {
        var nif = NifFile.Read(file);
        var found = false;
        foreach (var block in nif.Blocks.Where(block => block.Type == "BSShaderTextureSet"))
        {
            var textures = ReadSet(block.Data);
            if (textures.Count > 1 && textures[0].Length > 0 && replace.TryGetValue(NameOf(textures[0]), out var next))
            {
                textures[0] = next.Color;
                textures[1] = next.Normal ?? textures[1];
                block.Data = WriteSet(textures);
                found = true;
            }
        }

        return found ? nif.Write() : null;
    });

    /// <summary>Die Ausdehnung des sichtbaren Modells, ohne Scheide und Blut.</summary>
    public static (Vector3 Min, Vector3 Max)? BoundsOf(byte[] file) => Guard(() =>
    {
        var nif = NifFile.Read(file);
        return BoundsOf(Forms(nif).Where(form => IsBody(nif, form.Part)).SelectMany(form => form.Points));
    });

    private static (Vector3 Min, Vector3 Max)? BoundsOf(IEnumerable<Vector3> points)
    {
        (Vector3 Min, Vector3 Max)? result = null;
        foreach (var point in points)
        {
            result = result is { } box ? (Vector3.Min(box.Min, point), Vector3.Max(box.Max, point)) : (point, point);
        }

        return result;
    }

    /// <summary>Ersetzt die Form der Vorlage. Größe und Lage richten sich nach ihr, damit das Neue richtig in der Hand oder auf dem Boden liegt.</summary>
    /// <param name="weapon">Waffen zeigen mit der Spitze in die Richtung der Vorlage und behalten deren Kollision.</param>
    /// <param name="scale">1 ist so groß wie die Vorlage.</param>
    public static (byte[] File, (Vector3 Min, Vector3 Max) Bounds) Reshape(byte[] template, ObjModel model, string color, string normal, bool weapon, float scale) => Guard(() =>
    {
        var nif = NifFile.Read(template);
        if (nif.Stream != NifFile.SpecialStream)
        {
            throw new InvalidDataException("Die Vorlage hat ein ungewöhnliches Modell.");
        }

        if (weapon && nif.Blocks.Exists(block => block.Type is "BSBehaviorGraphExtraData" or "NiControllerManager"))
        {
            throw new InvalidDataException("Die Vorlage hat bewegliche Teile, zum Beispiel eine Sehne. Dafür geht nur ein eigenes Modell als .nif.");
        }

        var target = BoundsOf(Forms(nif).Where(form => IsBody(nif, form.Part)).SelectMany(form => form.Points))
            ?? throw new InvalidDataException("Die Vorlage hat keine feste Form. Nimm eine andere.");
        var fit = Fit(BoundsOf(model.Points)!.Value, target, weapon, scale);
        var points = model.Points.Select(point => Vector3.Transform(point, fit)).ToArray();
        var bounds = BoundsOf(points)!.Value;
        var geometry = new LegacyMesh.Geometry
        {
            Positions = points, Triangles = model.Triangles, Uvs = model.Uvs,
            Normals = model.Normals?.Select(direction => Vector3.Normalize(Vector3.TransformNormal(direction, fit))).ToArray(),
            Bounds = new Vector4((bounds.Min + bounds.Max) / 2, points.Max(point => Vector3.Distance(point, (bounds.Min + bounds.Max) / 2))),
        };
        LegacyMesh.CompleteNormals(geometry);

        var parts = Walk(nif);
        var hidden = nif.AddString("NordCoreHidden");
        foreach (var (index, part, _) in parts.Where(item => Shapes.Contains(nif.Blocks[item.Index].Type)))
        {
            // Der andere Name, damit Skyrim die alte Scheide oder das Blut nicht selbst wieder zeigt.
            var data = nif.Blocks[index].Data;
            BitConverter.TryWriteBytes(data, hidden);
            BitConverter.TryWriteBytes(data.AsSpan(part.FlagsAt), BitConverter.ToUInt32(data, part.FlagsAt) | Hidden);
        }

        if (!weapon)
        {
            ReplaceCollision(nif, parts, model.Parts.Count > MostParts ? [bounds] : model.Parts.Select(part => BoxOf(part, fit)).ToList());
        }

        var set = nif.Add("BSShaderTextureSet", WriteSet([color, normal, "", "", "", "", "", "", ""]));
        var shader = nif.Add("BSLightingShaderProperty", ShaderData(set));
        AddChild(nif, nif.Add("BSTriShape", ShapeData(nif.AddString("NordCore"), geometry, shader)));
        return (nif.Write(), bounds);
    });

    private static (Vector3 Min, Vector3 Max) BoxOf((Vector3 Min, Vector3 Max) box, Matrix4x4 place) =>
        BoundsOf(Enumerable.Range(0, 8).Select(i => Vector3.Transform(new((i & 1) == 0 ? box.Min.X : box.Max.X, (i & 2) == 0 ? box.Min.Y : box.Max.Y, (i & 4) == 0 ? box.Min.Z : box.Max.Z), place)))!.Value;

    private static Matrix4x4 Fit((Vector3 Min, Vector3 Max) model, (Vector3 Min, Vector3 Max) target, bool weapon, float scale)
    {
        // Zeilen: wohin X, Y und Z aus der OBJ-Datei zeigen. In Skyrim zeigt Z nach oben.
        var (right, up) = (Vector3.UnitX, Vector3.UnitZ);
        if (weapon)
        {
            // Die Spitze zeigt längs der Vorlage, die Schneide in ihre breite Richtung.
            var size = target.Max - target.Min;
            var order = new[] { 0, 1, 2 }.OrderByDescending(axis => size[axis]).ToArray();
            Vector3 Along(int axis)
            {
                var direction = Vector3.Zero;
                direction[axis] = target.Max[axis] >= -target.Min[axis] ? 1 : -1;
                return direction;
            }

            (up, right) = (Along(order[0]), Along(order[1]));
        }

        var turn = new Matrix4x4(right.X, right.Y, right.Z, 0, up.X, up.Y, up.Z, 0, 0, 0, 0, 0, 0, 0, 0, 1);
        var back = Vector3.Cross(right, up);
        (turn.M31, turn.M32, turn.M33) = (back.X, back.Y, back.Z);
        var turned = BoxOf(model, turn);
        var (have, want) = (turned.Max - turned.Min, target.Max - target.Min);
        var longest = Math.Max(have.X, Math.Max(have.Y, have.Z));
        if (longest <= 0)
        {
            throw new InvalidDataException("Das Modell hat keine Ausdehnung.");
        }

        var factor = Math.Max(want.X, Math.Max(want.Y, want.Z)) / longest * scale;
        // Unten bleibt unten: bei Waffen der Griff, sonst der Boden.
        Vector3 Anchor((Vector3 Min, Vector3 Max) box)
        {
            var center = (box.Min + box.Max) / 2;
            var end = Vector3.Dot(up, Vector3.One) > 0 ? box.Min : box.Max;
            return center + up * Vector3.Dot(end - center, up);
        }

        return turn * Matrix4x4.CreateTranslation(-Anchor(turned)) * Matrix4x4.CreateScale(factor) * Matrix4x4.CreateTranslation(Anchor(target));
    }

    private static void ReplaceCollision(NifFile nif, List<(int Index, Part Part, Matrix4x4 Place)> parts, List<(Vector3 Min, Vector3 Max)> boxes)
    {
        var holders = parts.Where(item => item.Part.Collision >= 0).ToList();
        if (holders.Count == 0)
        {
            return;
        }

        var body = BitConverter.ToInt32(nif.Blocks[holders[0].Part.Collision].Data, 6);
        if (holders.Count > 1 || body < 0 || nif.Blocks[body].Type is not ("bhkRigidBody" or "bhkRigidBodyT") || !Matrix4x4.Invert(holders[0].Place, out var inverse))
        {
            throw new InvalidDataException("Die Vorlage besteht aus mehreren beweglichen Teilen. Nimm eine einfachere Vorlage.");
        }

        var material = MaterialOf(nif, BitConverter.ToInt32(nif.Blocks[body].Data));
        var shapes = boxes.Select(box =>
        {
            var half = (box.Max - box.Min) / 2 / PhysicsUnit - new Vector3(Skin);
            half = Vector3.Max(half, new Vector3(0.005f));
            var solid = nif.Add("bhkBoxShape", Bytes(writer =>
            {
                writer.Write(material);
                writer.Write(Skin);
                writer.Write(0L);
                Write(writer, half);
                writer.Write(Skin);
            }));
            var place = Matrix4x4.CreateTranslation((box.Min + box.Max) / 2) * inverse;
            return nif.Add("bhkConvexTransformShape", Bytes(writer =>
            {
                writer.Write(solid);
                writer.Write(material);
                writer.Write(Skin);
                writer.Write(0L);
                foreach (var row in new[] { new Vector3(place.M11, place.M12, place.M13), new(place.M21, place.M22, place.M23), new(place.M31, place.M32, place.M33) })
                {
                    Write(writer, row.LengthSquared() > 0 ? Vector3.Normalize(row) : row);
                    writer.Write(0f);
                }

                Write(writer, place.Translation / PhysicsUnit);
                writer.Write(1f);
            }));
        }).ToList();
        var shape = shapes.Count == 1 ? shapes[0] : nif.Add("bhkListShape", Bytes(writer =>
        {
            writer.Write(shapes.Count);
            shapes.ForEach(writer.Write);
            writer.Write(material);
            foreach (var value in new uint[] { 0, 0, 0x8000_0000, 0, 0, 0x8000_0000 })
            {
                writer.Write(value);
            }

            writer.Write(shapes.Count);
            shapes.ForEach(_ => writer.Write(0));
        }));
        // bhkRigidBodyT hat eine eigene Drehung, die zur alten Form gehört.
        nif.Blocks[body].Type = "bhkRigidBody";
        BitConverter.TryWriteBytes(nif.Blocks[body].Data, shape);
    }

    // Bestimmt Klang und Funken. Bei zusammengesetzten Formen steht es zu tief verschachtelt, dann gilt Stein.
    private static uint MaterialOf(NifFile nif, int shape) => shape < 0 ? StoneMaterial : nif.Blocks[shape].Type switch
    {
        "bhkBoxShape" or "bhkSphereShape" or "bhkCapsuleShape" or "bhkConvexVerticesShape" => BitConverter.ToUInt32(nif.Blocks[shape].Data),
        "bhkConvexTransformShape" or "bhkTransformShape" => BitConverter.ToUInt32(nif.Blocks[shape].Data, 4),
        "bhkListShape" => MaterialOf(nif, BitConverter.ToInt32(nif.Blocks[shape].Data, 4)),
        _ => StoneMaterial,
    };

    private static void AddChild(NifFile nif, int child)
    {
        var data = nif.Blocks[nif.Root].Data;
        var list = ReadPart(data).End;
        var end = list + 4 + 4 * BitConverter.ToInt32(data, list);
        nif.Blocks[nif.Root].Data = [.. data[..list], .. BitConverter.GetBytes(BitConverter.ToInt32(data, list) + 1), .. data[(list + 4)..end], .. BitConverter.GetBytes(child), .. data[end..]];
    }

    private static byte[] ShaderData(int textures) => Bytes(writer =>
    {
        // Gewöhnliche Oberfläche ohne Zusätze: Glanz, Schatten, eigenes Leuchten (hier 0).
        writer.Write(0);
        writer.Write(-1);
        writer.Write(0);
        writer.Write(-1);
        writer.Write(0x8240_0301);
        writer.Write(0x8001);
        writer.Write(0L);
        writer.Write(1f);
        writer.Write(1f);
        writer.Write(textures);
        Write(writer, Vector3.Zero);
        writer.Write(1f);
        writer.Write(3);
        writer.Write(1f);
        writer.Write(0f);
        writer.Write(80f);
        Write(writer, Vector3.One);
        writer.Write(1f);
        writer.Write(0.3f);
        writer.Write(2f);
    });

    private static byte[] ShapeData(int name, LegacyMesh.Geometry geometry, int shader) => Bytes(writer =>
    {
        var layout = LegacyMesh.LayoutOf(geometry);
        writer.Write(name);
        writer.Write(0);
        writer.Write(-1);
        writer.Write(0x8000E);
        Write(writer, Vector3.Zero);
        Write(writer, Vector3.UnitX);
        Write(writer, Vector3.UnitY);
        Write(writer, Vector3.UnitZ);
        writer.Write(1f);
        writer.Write(-1);
        Write(writer, new Vector3(geometry.Bounds.X, geometry.Bounds.Y, geometry.Bounds.Z));
        writer.Write(geometry.Bounds.W);
        writer.Write(-1);
        writer.Write(shader);
        writer.Write(-1);
        writer.Write(layout);
        writer.Write((ushort)(geometry.Triangles.Length / 3));
        writer.Write((ushort)geometry.Positions.Length);
        writer.Write(geometry.Positions.Length * LegacyMesh.SizeOf(layout) + geometry.Triangles.Length * 2);
        LegacyMesh.WriteVertices(writer, geometry);
        LegacyMesh.WriteShorts(writer, geometry.Triangles);
        writer.Write(0);
    });

    private static byte[] Bytes(Action<BinaryWriter> write)
    {
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);
        write(writer);
        return output.ToArray();
    }

    private static void Write(BinaryWriter writer, Vector3 value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
    }
}
