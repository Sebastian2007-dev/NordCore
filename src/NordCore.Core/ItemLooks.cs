using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>
/// Das Aussehen eigener Gegenstände: von einem anderen Gegenstand, aus einer eigenen Textur oder einem eigenen Modell. Geänderte Modelle
/// entstehen auf dem PC des Spielers aus seinem eigenen Skyrim, weitergegeben wird davon nichts.
/// </summary>
/// <param name="folder">Der entpackte Data-Ordner der Mod.</param>
internal sealed partial class ItemLooks(string package, string folder, GameRecords game, GameArchives archives)
{
    /// <summary>Legt einen weiteren Eintrag im Plugin an und liefert seine Nummer.</summary>
    public delegate uint NewRecord(string kind, string name, ushort version, IEnumerable<(string Type, byte[] Data)> fields);

    private const byte Bow = 7, Crossbow = 9;

    /// <summary>Gehört NordCore. Eigene Dateien einer Mod dürfen hier nicht liegen.</summary>
    public static bool IsBuilt(string target) => target.StartsWith("meshes/nordcore/", StringComparison.OrdinalIgnoreCase)
        || target.StartsWith("textures/nordcore/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Alles Gebaute mit seinem Platz unter Data.</summary>
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"_[01]\.nif$", RegexOptions.IgnoreCase)]
    private static partial Regex WithWeight();

    private static byte[] Path8(string path) => [.. Encoding.UTF8.GetBytes(path.Replace('/', '\\')), 0];

    private static string PathOf(byte[] data) => Encoding.Latin1.GetString(data).TrimEnd('\0');

    private byte[] Asset(CustomItems.Item item, string key, string name) => Asset(name) ?? throw CustomItems.Problem(item.Id, $"„{key}“: Die Datei assets/{name} fehlt.");

    /// <summary>Eine Datei aus dem Ordner „assets“ der Mod oder null.</summary>
    public byte[]? Asset(string name)
    {
        string path;
        try
        {
            path = SafePath.Normalize(name);
        }
        catch (InvalidDataException)
        {
            path = "";
        }

        var file = Path.Combine(folder, SafePath.Normalize(SkMod.AssetsOf(package)), path);
        return path.Length > 0 && File.Exists(file) ? File.ReadAllBytes(file) : null;
    }

    /// <summary>Welche Farbe ein Boden aus Skyrim von weitem hat.</summary>
    public (byte Red, byte Green, byte Blue) GroundColor(uint ground)
    {
        var set = game.Find(ground)?.Fields().Find(field => field.Type == "TNAM").Data is { Length: 4 } id ? game.Find(BitConverter.ToUInt32(id)) : null;
        var file = set?.Fields().Find(field => field.Type == "TX00").Data;
        return file is not null && archives.Read("textures/" + PathOf(file).Replace('\\', '/')) is { } texture && ImageTexture.AverageOf(texture) is { } color ? color : ((byte)48, (byte)46, (byte)40);
    }

    /// <summary>Eine Datei aus Skyrims Archiven oder null.</summary>
    public byte[]? OfGame(string path) => archives.Read(path);

    /// <summary>Der Ordner unter Data für gebaute Texturen, mit Schrägstrich am Ende.</summary>
    public string Textures => $"textures/nordcore/{package}/";

    /// <param name="model">Wie im Plugin, also unter „meshes“.</param>
    private byte[]? Mesh(string model)
    {
        var path = "meshes/" + model.Replace('\\', '/').TrimStart('/');
        var own = Path.Combine(folder, SafePath.Normalize(path));
        return File.Exists(own) ? File.ReadAllBytes(own) : archives.Read(path);
    }

    private string Texture(CustomItems.Item item, string key, string name)
    {
        if (!ImageTexture.IsImage(name))
        {
            throw CustomItems.Problem(item.Id, $"„{key}“ muss ein Bild als .png oder .jpg sein.");
        }

        var target = $"textures/nordcore/{package}/{Path.ChangeExtension(name.Replace('\\', '/').ToLowerInvariant(), null)}.dds";
        if (!Files.ContainsKey(target))
        {
            var image = Asset(item, key, name);
            try
            {
                Files[target] = ImageTexture.ToDds(image);
            }
            catch (InvalidDataException e)
            {
                throw CustomItems.Problem(item.Id, $"assets/{name}: {e.Message}");
            }
        }

        return target.Replace('/', '\\');
    }

    // Eine ebene Oberfläche mit wenig Glanz.
    private string FlatNormal()
    {
        var target = $"textures/nordcore/{package}/flat_n.dds";
        Files.TryAdd(target, ImageTexture.Plain(128, 128, 255, 40));
        return target.Replace('/', '\\');
    }

    public void Apply(CustomItems.Item item, string kind, List<(string Type, byte[] Data)> fields, NewRecord add)
    {
        var (look, model) = (item.Text("look"), item.Text("model"));
        var hasTexture = item.Json.TryGetProperty("texture", out var texture);
        if (look is not null && model is not null)
        {
            throw CustomItems.Problem(item.Id, "Nimm entweder „look“ oder „model“, nicht beides.");
        }

        var isObj = model?.EndsWith(".obj", StringComparison.OrdinalIgnoreCase) == true;
        if (item.Json.TryGetProperty("scale", out _) && !isObj)
        {
            throw CustomItems.Problem(item.Id, "„scale“ geht nur zusammen mit einem Modell als .obj.");
        }

        if (item.Text("normal") is not null && !hasTexture)
        {
            throw CustomItems.Problem(item.Id, "„normal“ braucht auch eine „texture“.");
        }

        if (look is not null)
        {
            TakeLook(item, kind, look, fields);
        }

        try
        {
            if (isObj)
            {
                UseObj(item, kind, model!, hasTexture ? texture : throw CustomItems.Problem(item.Id, "Zu einem Modell als .obj gehört auch eine „texture“."), fields, add);
                return;
            }

            if (model is not null)
            {
                UseNif(item, kind, model, fields, add);
            }

            if (hasTexture)
            {
                Retexture(item, kind, texture, fields, add);
            }
        }
        catch (InvalidDataException e) when (!e.Message.StartsWith(CustomItems.FileName))
        {
            throw CustomItems.Problem(item.Id, e.Message);
        }
    }

    private static readonly string[] BeforeModel = ["DEST", "KSIZ", "YNAM", "ZNAM", "ICON", "ETYP", "BIDS", "BAMT", "INAM", "PNAM", "COCT", "FNAM", "DESC", "DATA", "DNAM", "ENIT"];

    private static void SetModel(List<(string Type, byte[] Data)> fields, string model)
    {
        // MODT merkt sich die alten Texturen, MODS tauscht einzelne aus. Beides passt nicht mehr.
        fields.RemoveAll(field => field.Type is "MODT" or "MODS");
        var index = fields.FindIndex(field => field.Type == "MODL");
        if (index >= 0)
        {
            fields[index] = ("MODL", Path8(model));
            return;
        }

        index = fields.FindIndex(field => BeforeModel.Contains(field.Type));
        fields.Insert(index < 0 ? fields.Count : index, ("MODL", Path8(model)));
    }

    private static byte[]? Field(List<(string Type, byte[] Data)> fields, string type) => fields.Find(field => field.Type == type).Data;

    private void TakeLook(CustomItems.Item item, string kind, string look, List<(string Type, byte[] Data)> fields)
    {
        var other = game.Find(look) is { } found && found.Kind == kind ? found.Fields()
            : throw CustomItems.Problem(item.Id, $"„look“: „{look}“ {(game.Find(look) is null ? $"gibt es in Skyrim nicht.{game.Suggest(look)}" : "ist etwas anderes als die Vorlage.")}");
        if (kind == "ARMO")
        {
            string[] parts = ["MOD2", "MO2T", "MO2S", "MOD4", "MO4T", "MO4S", "MODL"];
            var slots = Field(other, "BOD2");
            if (slots is null || Field(fields, "BOD2") is not { } own || !slots.AsSpan(0, 4).SequenceEqual(own.AsSpan(0, 4)))
            {
                throw CustomItems.Problem(item.Id, $"„look“: „{look}“ wird an einer anderen Stelle getragen als „{item.Like}“.");
            }

            foreach (var type in parts)
            {
                var index = fields.FindIndex(field => field.Type == type);
                fields.RemoveAll(field => field.Type == type);
                index = index >= 0 ? index : fields.FindIndex(field => field.Type is "BOD2" or "DATA");
                fields.InsertRange(index, other.Where(field => field.Type == type));
            }

            return;
        }

        if (kind == "WEAP")
        {
            if (Field(other, "DNAM")?[0] != Field(fields, "DNAM")?[0])
            {
                throw CustomItems.Problem(item.Id, $"„look“: „{look}“ ist eine andere Art Waffe als „{item.Like}“.");
            }

            SetFirstPerson(fields, Field(other, "WNAM"));
        }

        if (Field(other, "MODL") is not { } model)
        {
            throw CustomItems.Problem(item.Id, $"„look“: „{look}“ hat kein eigenes Modell.");
        }

        SetModel(fields, PathOf(model));
        var place = fields.FindIndex(field => field.Type == "MODL") + 1;
        fields.InsertRange(place, other.Where(field => field.Type is "MODT" or "MODS"));
        if (Field(other, "OBND") is { } bounds)
        {
            SetBounds(fields, bounds);
        }
    }

    private static void SetBounds(List<(string Type, byte[] Data)> fields, byte[] bounds)
    {
        var index = fields.FindIndex(field => field.Type == "OBND");
        if (index >= 0)
        {
            fields[index] = ("OBND", bounds);
        }
    }

    private static void SetBounds(List<(string Type, byte[] Data)> fields, (System.Numerics.Vector3 Min, System.Numerics.Vector3 Max) box)
    {
        static byte[] Whole(float value) => BitConverter.GetBytes((short)Math.Clamp(MathF.Round(value), short.MinValue, short.MaxValue));
        SetBounds(fields, [.. Whole(box.Min.X), .. Whole(box.Min.Y), .. Whole(box.Min.Z), .. Whole(box.Max.X), .. Whole(box.Max.Y), .. Whole(box.Max.Z)]);
    }

    private static void SetFirstPerson(List<(string Type, byte[] Data)> fields, byte[]? id)
    {
        var index = fields.FindIndex(field => field.Type == "WNAM");
        fields.RemoveAll(field => field.Type == "WNAM");
        if (id is not null)
        {
            index = index >= 0 ? index : fields.FindIndex(field => field.Type is "SNAM" or "XNAM" or "NAM7" or "TNAM" or "UNAM" or "NAM9" or "NAM8" or "DATA");
            fields.Insert(index, ("WNAM", id));
        }
    }

    // In der Ich-Ansicht hat jede Waffe ein eigenes Modell, das als eigener Eintrag angelegt ist.
    private GameRecord? FirstPerson(List<(string Type, byte[] Data)> fields) => Field(fields, "WNAM") is { Length: 4 } id ? game.Find(BitConverter.ToUInt32(id)) : null;

    private static uint AddFirstPerson(CustomItems.Item item, GameRecord old, string model, NewRecord add)
    {
        var fields = old.Fields().Where(field => field.Type != "EDID").ToList();
        SetModel(fields, model);
        return add("STAT", item.Id + "_FirstPerson", old.Version, fields);
    }

    private string AddMesh(string name, byte[] content)
    {
        Files[$"meshes/nordcore/{package}/{name}.nif"] = content;
        return $"nordcore\\{package}\\{name}.nif";
    }

    private void UseNif(CustomItems.Item item, string kind, string model, List<(string Type, byte[] Data)> fields, NewRecord add)
    {
        var path = model.Replace('\\', '/').TrimStart('/');
        path = path.StartsWith("meshes/", StringComparison.OrdinalIgnoreCase) ? path["meshes/".Length..] : path;
        if (!path.EndsWith(".nif", StringComparison.OrdinalIgnoreCase))
        {
            throw CustomItems.Problem(item.Id, "„model“ muss auf .obj oder .nif enden.");
        }

        var mesh = (path.Split('/').Contains("..") ? null : Mesh(path))
            ?? throw CustomItems.Problem(item.Id, $"„model“: meshes/{path} gibt es weder in Skyrim noch im Ordner „data“ dieser Mod.");
        SetModel(fields, path);
        // Modelle für das alte Skyrim wandelt NordCore erst danach um, dann bleibt die Größe der Vorlage eingetragen.
        if (!LegacyMesh.IsLegacy(mesh) && ModelBuilder.BoundsOf(mesh) is { } bounds)
        {
            SetBounds(fields, bounds);
        }

        if (kind == "WEAP" && FirstPerson(fields) is { } first)
        {
            SetFirstPerson(fields, BitConverter.GetBytes(AddFirstPerson(item, first, path, add)));
        }
    }

    private void UseObj(CustomItems.Item item, string kind, string name, JsonElement texture, List<(string Type, byte[] Data)> fields, NewRecord add)
    {
        if (texture.ValueKind != JsonValueKind.String)
        {
            throw CustomItems.Problem(item.Id, "Zu einem Modell als .obj gehört genau eine „texture“.");
        }

        if (kind == "WEAP" && Field(fields, "DNAM")?[0] is Bow or Crossbow)
        {
            throw CustomItems.Problem(item.Id, "Bögen und Armbrüste bewegen sich beim Spannen. Dafür geht nur ein Modell als .nif.");
        }

        ObjModel model;
        try
        {
            model = ObjModel.Read(Asset(item, "model", name));
        }
        catch (InvalidDataException e) when (!e.Message.StartsWith(CustomItems.FileName))
        {
            throw CustomItems.Problem(item.Id, $"assets/{name}: {e.Message}");
        }

        var color = Texture(item, "texture", texture.GetString()!);
        var normal = item.Text("normal") is { } own ? Texture(item, "normal", own) : FlatNormal();
        var scale = (float)(item.Number("scale", 1000) ?? 1);
        if (scale <= 0)
        {
            throw CustomItems.Problem(item.Id, "„scale“ muss größer als 0 sein.");
        }

        byte[] Template(byte[]? path) => path is null ? throw CustomItems.Problem(item.Id, $"Die Vorlage „{item.Like}“ hat kein Modell, das sich ersetzen lässt.")
            : Mesh(PathOf(path)) ?? throw CustomItems.Problem(item.Id, $"Das Modell der Vorlage „{item.Like}“ fehlt in Skyrims Archiven.");
        var (file, bounds) = ModelBuilder.Reshape(Template(Field(fields, "MODL")), model, color, normal, kind == "WEAP", scale);
        SetModel(fields, AddMesh(item.Id, file));
        SetBounds(fields, bounds);
        // Eine zerbrechende Vorlage würde beim Zerbrechen wieder ihr altes Aussehen zeigen.
        fields.RemoveAll(field => field.Type is "DEST" or "DSTD" or "DMDL" or "DMDT" or "DMDS" or "DSTF");
        if (kind == "WEAP" && FirstPerson(fields) is { } first)
        {
            var hands = ModelBuilder.Reshape(Template(Field(first.Fields(), "MODL")), model, color, normal, true, scale).File;
            SetFirstPerson(fields, BitConverter.GetBytes(AddFirstPerson(item, first, AddMesh(item.Id + "_FirstPerson", hands), add)));
        }
    }

    private void Retexture(CustomItems.Item item, string kind, JsonElement texture, List<(string Type, byte[] Data)> fields, NewRecord add)
    {
        var worn = kind != "ARMO" ? [] : fields.Where(field => field.Type == "MODL" && field.Data.Length == 4).Select(field => game.Find(BitConverter.ToUInt32(field.Data)))
            .OfType<GameRecord>().Select(record => (Record: record, Fields: record.Fields().Where(field => field.Type != "EDID").ToList())).ToList();
        // Was man am Körper oder in der Hand sieht, bestimmt, welche Textur gemeint ist.
        var main = (kind == "ARMO" ? worn.SelectMany(part => new[] { Field(part.Fields, "MOD2"), Field(part.Fields, "MOD3") }) : [Field(fields, "MODL")])
            .OfType<byte[]>().Select(path => Mesh(PathOf(path))).OfType<byte[]>().ToList();
        if (main.Count == 0)
        {
            throw CustomItems.Problem(item.Id, $"Zu „{item.Text("look") ?? item.Text("model") ?? item.Like}“ gibt es kein Modell, das eine Textur bekommen kann.");
        }

        var normal = item.Text("normal") is { } own ? Texture(item, "normal", own) : null;
        var replace = new Dictionary<string, (string, string?)>(StringComparer.OrdinalIgnoreCase);
        if (texture.ValueKind == JsonValueKind.String)
        {
            var color = Texture(item, "texture", texture.GetString()!);
            main.Select(ModelBuilder.MainTexture).OfType<string>().ToList().ForEach(name => replace[name] = (color, normal));
        }
        else
        {
            var known = main.SelectMany(ModelBuilder.Textures).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var part in texture.EnumerateObject())
            {
                if (part.Value.ValueKind != JsonValueKind.String || !known.Contains(part.Name, StringComparer.OrdinalIgnoreCase))
                {
                    throw CustomItems.Problem(item.Id, $"„texture“: Eine Textur „{part.Name}“ hat dieses Modell nicht. Möglich sind: {string.Join(", ", known)}.");
                }

                replace[part.Name] = (Texture(item, "texture", part.Value.GetString()!), normal);
            }
        }

        if (replace.Count == 0)
        {
            throw CustomItems.Problem(item.Id, "Dieses Modell hat keine Textur, die sich austauschen lässt.");
        }

        var count = 0;
        // Null, wenn die Textur in diesem Modell nicht vorkommt. Dann bleibt es, wie es ist.
        string? Change(byte[]? path, string name)
        {
            if (path is null || Mesh(PathOf(path)) is not { } mesh || ModelBuilder.Retexture(mesh, replace) is not { } changed)
            {
                return null;
            }

            count++;
            if (!WithWeight().IsMatch(PathOf(path)))
            {
                return AddMesh(name, changed);
            }

            // Von Kleidung gibt es zwei Fassungen, dünn (_0) und kräftig (_1). Skyrim mischt sie nach dem Gewicht der Figur.
            foreach (var weight in new[] { "_0", "_1" })
            {
                if (Mesh(WithWeight().Replace(PathOf(path), weight + ".nif")) is { } other && ModelBuilder.Retexture(other, replace) is { } half)
                {
                    AddMesh(name + weight, half);
                }
            }

            return $"nordcore\\{package}\\{name}_1.nif";
        }

        if (kind != "ARMO")
        {
            if (Change(Field(fields, "MODL"), item.Id) is { } model)
            {
                SetModel(fields, model);
            }

            if (kind == "WEAP" && FirstPerson(fields) is { } first && Change(Field(first.Fields(), "MODL"), item.Id + "_FirstPerson") is { } hands)
            {
                SetFirstPerson(fields, BitConverter.GetBytes(AddFirstPerson(item, first, hands, add)));
            }
        }
        else
        {
            ChangeModels(fields, item.Id + "_Ground");
            foreach (var (index, part) in worn.Index())
            {
                var before = count;
                ChangeModels(part.Fields, $"{item.Id}_Worn{index + 1}");
                if (count > before)
                {
                    var id = add("ARMA", $"{item.Id}_Worn{index + 1}", part.Record.Version, part.Fields);
                    var place = fields.FindIndex(field => field.Type == "MODL" && field.Data.Length == 4 && BitConverter.ToUInt32(field.Data) == part.Record.Id);
                    fields[place] = ("MODL", BitConverter.GetBytes(id));
                }
            }
        }

        if (count == 0)
        {
            throw CustomItems.Problem(item.Id, "Dieses Modell hat keine Textur, die sich austauschen lässt.");
        }

        void ChangeModels(List<(string Type, byte[] Data)> list, string name)
        {
            foreach (var slot in "2345")
            {
                var index = list.FindIndex(field => field.Type == $"MOD{slot}");
                if (index >= 0 && Change(list[index].Data, $"{name}_{slot}") is { } next)
                {
                    list[index] = ($"MOD{slot}", Path8(next));
                    list.RemoveAll(field => field.Type == $"MO{slot}T" || field.Type == $"MO{slot}S");
                }
            }
        }
    }
}
