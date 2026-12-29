using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>
/// Eigene Gegenstände und Weltobjekte aus der items.json einer .skmod. Jeder entsteht aus einer Vorlage in Skyrim: NordCore kopiert ihren Eintrag aus der
/// Skyrim.esm des Spielers und ändert nur, was in der Datei steht. Beschrieben in docs/skmod.md.
/// </summary>
internal static partial class CustomItems
{
    public const string FileName = "items.json";

    private const uint FirstId = 0x800;
    private const uint IdCount = 0x800;
    private const uint OwnPlugin = 0x0100_0000;
    private const uint PriceIsSet = 1;
    private const uint IsCompressed = 0x40000;
    private const ushort RecordVersion = 44;
    private const ushort DefaultCharge = 1000;

    private static readonly Dictionary<string, string> Benches = new()
    {
        ["forge"] = "CraftingSmithingForge", ["skyforge"] = "CraftingSmithingSkyforge", ["smelter"] = "CraftingSmelter",
        ["tanning"] = "CraftingTanningRack", ["cooking"] = "CraftingCookpot",
    };

    private static readonly string[] Common = ["id", "name", "like"];
    private static readonly string[] Carried = ["value", "weight", "recipe"];
    private static readonly string[] Looks = ["look", "model", "scale", "texture", "normal"];

    /// <summary>Was sich je Art zusätzlich ändern lässt.</summary>
    private static readonly Dictionary<string, string[]> Extra = new()
    {
        ["WEAP"] = [.. Carried, .. Looks, "description", "damage", "speed", "reach", "enchantment", "charge", "improve"],
        ["ARMO"] = [.. Carried, "look", "texture", "normal", "description", "armor", "enchantment", "improve"],
        ["AMMO"] = [.. Carried, .. Looks, "description", "damage"],
        ["ALCH"] = [.. Carried, .. Looks, "strength", "duration"],
        ["BOOK"] = [.. Carried, .. Looks, "description", "text"],
        ["MISC"] = [.. Carried, .. Looks],
        ["STAT"] = Looks,
        ["MSTT"] = Looks,
        ["ACTI"] = [.. Looks, "action"],
        ["CONT"] = [.. Looks, "contents"],
        ["FURN"] = Looks,
        ["DOOR"] = Looks,
        ["FLOR"] = [.. Looks, "action"],
        ["LIGH"] = [.. Looks, "radius", "color"],
    };

    /// <summary>Was in eine Tasche passt, also Zutat oder Inhalt einer Truhe sein kann.</summary>
    private static readonly HashSet<string> Holdable = ["WEAP", "ARMO", "AMMO", "ALCH", "INGR", "BOOK", "MISC", "SLGM"];

    /// <summary>Diese Arten haben im Spiel keinen sichtbaren Namen.</summary>
    private static readonly HashSet<string> Nameless = ["STAT", "MSTT", "LIGH"];

    private static readonly HashSet<string> Texts = ["id", "name", "like", "description", "text", "enchantment", "look", "model", "normal", "action", "color"];
    private static readonly HashSet<string> Numbers = ["value", "weight", "damage", "speed", "reach", "charge", "armor", "strength", "duration", "scale", "radius"];

    internal sealed record Item(string Id, string? Name, string Like, JsonElement Json)
    {
        public string? Text(string key) => Json.TryGetProperty(key, out var value) ? value.GetString() : null;

        public double? Number(string key, double limit)
        {
            if (!Json.TryGetProperty(key, out var value))
            {
                return null;
            }

            var number = value.GetDouble();
            return number >= 0 && number <= limit ? number : throw Problem(Id, $"„{key}“ muss zwischen 0 und {limit:0} liegen.");
        }

        public uint? Whole(string key, uint limit = 1_000_000) => Number(key, limit) is not { } number ? null
            : number == Math.Floor(number) ? (uint)number : throw Problem(Id, $"„{key}“ muss eine ganze Zahl sein.");
    }

    public static string PluginOf(string package) => package + ".esp";

    internal static InvalidDataException Problem(string id, string text) => new($"{FileName}, „{id}“: {text}");

    /// <summary>Prüft alles, was sich ohne das Spiel prüfen lässt.</summary>
    /// <exception cref="InvalidDataException">Die Meldung nennt die Stelle und was dort hilft.</exception>
    public static void Check(byte[] json) => Read(json);

    private static List<Item> Read(byte[] json)
    {
        var items = new List<Item>();
        foreach (var (id, json1) in ModJson.List(json, FileName))
        {
            string Required(string key) => ModJson.Required(json1, key) ?? throw Problem(id, $"Die Angabe „{key}“ fehlt.");
            foreach (var property in json1.EnumerateObject())
            {
                var kind = property.Value.ValueKind;
                var problem = Texts.Contains(property.Name) ? kind == JsonValueKind.String ? null : "muss ein Text sein"
                    : Numbers.Contains(property.Name) ? kind == JsonValueKind.Number ? null : "muss eine Zahl sein, ohne Anführungszeichen"
                    : property.Name == "texture" ? kind is JsonValueKind.String or JsonValueKind.Object ? null : "muss ein Dateiname sein"
                    : property.Name is "recipe" or "improve" or "contents" ? kind == JsonValueKind.Object ? null : "gehört in geschweifte Klammern"
                    : "gibt es nicht";
                if (problem is not null)
                {
                    throw Problem(id, $"„{property.Name}“ {problem}.");
                }
            }

            items.Add(new Item(id, json1.TryGetProperty("name", out _) ? Required("name") : null, Required("like"), json1));
        }

        return items;
    }

    /// <summary>Baut das Plugin. Dieselbe Datei ergibt mit derselben Skyrim.esm immer dasselbe.</summary>
    /// <param name="json">Die items.json oder null.</param>
    /// <param name="looks">Baut Modelle und Texturen. Hinterher stehen sie in looks.Files.</param>
    /// <param name="worlds">Die worlds.json oder null.</param>
    public static byte[] Build(byte[]? json, GameRecords game, ItemLooks looks, byte[]? worlds = null)
    {
        var items = json is null ? [] : Read(json);
        var ids = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<uint>();

        // Spielstände merken sich die Nummer. Sie hängt am Namen, damit neue Einträge am Ende der Liste nichts verschieben.
        uint NewId(string name)
        {
            var hash = 2166136261u;
            foreach (var letter in name.ToLowerInvariant())
            {
                hash = (hash ^ letter) * 16777619u;
            }

            if (used.Count == IdCount)
            {
                throw new InvalidDataException($"Die {FileName} ist zu groß: Mehr als {IdCount} Gegenstände und Rezepte passen nicht in eine Mod.");
            }

            var id = hash % IdCount;
            while (!used.Add(id))
            {
                id = (id + 1) % IdCount;
            }

            return OwnPlugin | FirstId + id;
        }

        foreach (var item in items)
        {
            ids[item.Id] = NewId(item.Id);
        }

        var groups = new SortedDictionary<string, List<byte[]>>(StringComparer.Ordinal);
        void Add(string kind, byte[] record)
        {
            if (!groups.TryGetValue(kind, out var records))
            {
                groups[kind] = records = [];
            }

            records.Add(record);
        }

        foreach (var item in items)
        {
            var template = game.Find(item.Like) ?? throw Problem(item.Id, $"Die Vorlage „{item.Like}“ gibt es in Skyrim nicht.{game.Suggest(item.Like)}");
            if (!Extra.TryGetValue(template.Kind, out var extra))
            {
                throw Problem(item.Id, $"„{item.Like}“ taugt nicht als Vorlage. Möglich sind Waffen, Rüstungen, Pfeile, Tränke, Essen, Bücher, Verschiedenes, Truhen, Möbel, Türen, Pflanzen, Lichter und andere Objekte aus der Welt.");
            }

            if (item.Json.EnumerateObject().Select(property => property.Name).FirstOrDefault(name => !Common.Contains(name) && !extra.Contains(name)) is { } wrong)
            {
                throw Problem(item.Id, $"„{wrong}“ passt nicht zu „{item.Like}“. Möglich sind dort: {string.Join(", ", Common.Concat(extra))}.");
            }

            if (item.Name is null && !Nameless.Contains(template.Kind))
            {
                throw Problem(item.Id, "Die Angabe „name“ fehlt.");
            }

            var fields = Change(item, template, ids, game);
            looks.Apply(item, template.Kind, fields, (kind, name, version, extraFields) =>
            {
                var id = NewId(name);
                Add(kind, Record(kind, id, version, [("EDID", Ascii(name)), .. extraFields]));
                return id;
            });
            Add(template.Kind, Record(template.Kind, ids[item.Id], template.Version, fields, template.Flags & ~IsCompressed));
            foreach (var recipe in Recipes(item, template.Kind, ids, game))
            {
                Add("COBJ", Record("COBJ", NewId(recipe.Name), RecordVersion, [("EDID", Ascii(recipe.Name)), .. recipe.Fields]));
            }
        }

        return Plugin(groups, worlds is null ? null : CustomWorlds.Build(worlds, game, looks.Asset, ids, NewId));
    }

    private static List<(string Type, byte[] Data)> Change(Item item, GameRecord template, Dictionary<string, uint> ids, GameRecords game)
    {
        // Die Skripte der Vorlage gehören meist zu einer Quest. TNAM bei Rüstungen und CNAM bei Waffen würden Werte von anderswo übernehmen.
        // RNAM ist bei Objekten ein Text und stünde hier nur als Nummer.
        var kind = template.Kind;
        var fields = template.Fields().Where(field => field.Type is not ("VMAD" or "ONAM" or "EDID") && (kind, field.Type) is not (("ARMO", "TNAM") or ("WEAP", "CNAM") or ("ACTI", "RNAM") or ("FLOR", "RNAM"))).ToList();

        void Set(string type, byte[] data, params string[] before)
        {
            var index = fields.FindIndex(field => field.Type == type);
            if (index >= 0)
            {
                fields[index] = (type, data);
                return;
            }

            index = fields.FindIndex(field => before.Contains(field.Type));
            fields.Insert(index < 0 ? fields.Count : index, (type, data));
        }

        byte[] Bytes(string type, int length) => fields.Find(field => field.Type == type).Data is { } data && data.Length >= length
            ? data : throw Problem(item.Id, $"Die Vorlage „{item.Like}“ ist anders aufgebaut als erwartet.");

        void Whole(string type, int offset, uint? value)
        {
            if (value is { } number)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(Bytes(type, offset + 4).AsSpan(offset), number);
            }
        }

        void Real(string type, int offset, double? value)
        {
            if (value is { } number)
            {
                BinaryPrimitives.WriteSingleLittleEndian(Bytes(type, offset + 4).AsSpan(offset), (float)number);
            }
        }

        // Texte stehen in Skyrim.esm nur als Nummer. Ohne eigenen Text bleibt das Feld deshalb leer.
        fields.RemoveAll(field => field.Type == "FULL" && Nameless.Contains(kind));
        if (!Nameless.Contains(kind))
        {
            Set("FULL", Utf8(item.Name!), "EITM", "MODL", "MOD2", "ICON", "DESC", "KSIZ", "PNAM", "FNAM", "DATA");
        }

        var value = item.Whole("value");
        var weight = item.Number("weight", 10_000);
        switch (kind)
        {
            case "WEAP":
                Whole("DATA", 0, value);
                Real("DATA", 4, weight);
                if (item.Whole("damage", ushort.MaxValue) is { } damage)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(Bytes("DATA", 10).AsSpan(8), (ushort)damage);
                }

                Real("DNAM", 4, item.Number("speed", 10));
                Real("DNAM", 8, item.Number("reach", 10));
                break;
            case "ARMO":
                Whole("DATA", 0, value);
                Real("DATA", 4, weight);
                // Skyrim speichert den Rüstungswert in Hundertsteln.
                Whole("DNAM", 0, item.Number("armor", 10_000) is { } armor ? (uint)Math.Round(armor * 100) : null);
                break;
            case "AMMO":
                Real("DATA", 8, item.Number("damage", 10_000));
                Whole("DATA", 12, value);
                Real("DATA", 16, weight);
                break;
            case "ALCH":
                Real("DATA", 0, weight);
                Whole("ENIT", 0, value);
                if (value is not null)
                {
                    // Sonst berechnet Skyrim den Preis selbst aus der Wirkung.
                    Whole("ENIT", 4, BinaryPrimitives.ReadUInt32LittleEndian(Bytes("ENIT", 8).AsSpan(4)) | PriceIsSet);
                }

                Real("EFIT", 0, item.Number("strength", 1_000_000));
                Whole("EFIT", 8, item.Whole("duration"));
                break;
            case "BOOK":
                Whole("DATA", 8, value);
                Real("DATA", 12, weight);
                Set("CNAM", Utf8(item.Text("description") ?? ""));
                break;
            case "MISC":
                Whole("DATA", 0, value);
                Real("DATA", 4, weight);
                break;
            case "ACTI" or "FLOR" when item.Text("action") is { } action:
                Set("RNAM", Utf8(action), "FNAM", "PFIG", "SNAM", "KNAM");
                break;
            case "CONT":
                // Sonst leert Skyrim die Truhe nach einigen Tagen, und mit ihr alles, was jemand hineingelegt hat.
                Bytes("DATA", 1)[0] &= 0xFD;
                if (item.Json.TryGetProperty("contents", out var contents))
                {
                    fields.RemoveAll(field => field.Type is "COCT" or "CNTO" or "COED");
                    var parts = contents.EnumerateObject().Any() ? Parts(item, contents, ids, game) : [];
                    var place = fields.FindIndex(field => field.Type is "DEST" or "DATA");
                    fields.InsertRange(place, parts);
                }

                break;
            case "LIGH":
                Whole("DATA", 4, item.Whole("radius", 10_000));
                if (item.Text("color") is { } color)
                {
                    if (color.Length != 7 || color[0] != '#' || !uint.TryParse(color[1..], System.Globalization.NumberStyles.AllowHexSpecifier, null, out var rgb))
                    {
                        throw Problem(item.Id, "„color“ ist eine Farbe wie \"#FFAA33\".");
                    }

                    var data = Bytes("DATA", 12);
                    (data[8], data[9], data[10]) = ((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                }

                break;
        }

        if (kind is "WEAP" or "ARMO" or "AMMO" or "BOOK")
        {
            Set("DESC", Utf8((kind == "BOOK" ? item.Text("text") : item.Text("description")) ?? ""), "KSIZ", "INAM", "DATA");
        }
        else
        {
            fields.RemoveAll(field => field.Type == "DESC");
        }

        if (item.Text("enchantment") is { } enchantment)
        {
            var record = game.Find(enchantment) is { Kind: "ENCH" } found ? found
                : throw Problem(item.Id, $"Die Verzauberung „{enchantment}“ gibt es in Skyrim nicht.{game.Suggest(enchantment)}");
            // Bei Rüstungen wirkt sie dauernd, bei Waffen mit jedem Treffer.
            var constant = record.Fields().Find(field => field.Type == "ENIT").Data is { Length: >= 12 } data && BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) == 0;
            if (constant != (kind == "ARMO"))
            {
                throw Problem(item.Id, $"Die Verzauberung „{enchantment}“ ist für {(constant ? "Rüstungen" : "Waffen")} gemacht.");
            }

            string[] next = kind == "WEAP" ? ["DEST", "ETYP", "BIDS", "BAMT", "YNAM", "ZNAM", "KSIZ", "DESC"] : ["MOD2", "MO2T", "ICON", "MOD4", "BOD2", "BODT"];
            Set("EITM", Number(record.Id), [.. next, "EAMT"]);
            if (kind == "WEAP")
            {
                var charge = new byte[2];
                BinaryPrimitives.WriteUInt16LittleEndian(charge, (ushort)(item.Whole("charge", ushort.MaxValue) ?? DefaultCharge));
                Set("EAMT", charge, next);
            }
        }
        else if (item.Whole("charge", ushort.MaxValue) is not null)
        {
            throw Problem(item.Id, "„charge“ braucht auch eine „enchantment“.");
        }

        fields.Insert(0, ("EDID", Ascii(item.Id)));
        return fields;
    }

    private static IEnumerable<(string Name, List<(string, byte[])> Fields)> Recipes(Item item, string kind, Dictionary<string, uint> ids, GameRecords game)
    {
        if (item.Json.TryGetProperty("recipe", out var recipe))
        {
            foreach (var property in recipe.EnumerateObject().Where(property => property.Name is not ("at" or "needs" or "count")))
            {
                throw Problem(item.Id, $"„{property.Name}“ gibt es in „recipe“ nicht. Möglich sind: at, needs, count.");
            }

            var at = recipe.TryGetProperty("at", out var place) && place.ValueKind == JsonValueKind.String ? place.GetString()! : "";
            if (!Benches.TryGetValue(at, out var bench))
            {
                throw Problem(item.Id, $"In „recipe“ muss „at“ eine Werkbank nennen: {string.Join(", ", Benches.Keys)}.");
            }

            var count = 1;
            if (recipe.TryGetProperty("count", out var amount) && (amount.ValueKind != JsonValueKind.Number || !amount.TryGetInt32(out count) || count is < 1 or > 1000))
            {
                throw Problem(item.Id, "In „recipe“ muss „count“ zwischen 1 und 1000 liegen.");
            }

            if (!recipe.TryGetProperty("needs", out var needs))
            {
                throw Problem(item.Id, "In „recipe“ fehlt „needs“, zum Beispiel { \"IngotIron\": 2 }.");
            }

            yield return (item.Id + "_Recipe", RecipeFields(item, needs, ids, game, bench, count, []));
        }

        if (item.Json.TryGetProperty("improve", out var improve))
        {
            // Verzaubertes verbessern darf nur, wer die passende Fähigkeit hat. Diese Bedingung stammt aus Skyrims eigenen Rezepten.
            var (bench, model) = kind == "WEAP" ? ("CraftingSmithingSharpeningWheel", "TemperWeaponIronSword") : ("CraftingSmithingArmorTable", "TemperArmorIronCuirass");
            var conditions = game.Find(model)?.Fields().Where(field => field.Type == "CTDA").ToList() ?? [];
            yield return (item.Id + "_Improve", RecipeFields(item, improve, ids, game, bench, 1, conditions));
        }
    }

    private static List<(string, byte[])> RecipeFields(
        Item item, JsonElement needs, Dictionary<string, uint> ids, GameRecords game, string bench, int count, List<(string, byte[])> conditions)
    {
        if (needs.ValueKind != JsonValueKind.Object || !needs.EnumerateObject().Any())
        {
            throw Problem(item.Id, "Die Zutaten stehen in geschweiften Klammern, zum Beispiel { \"IngotIron\": 2 }.");
        }

        var station = game.Find(bench) ?? throw new InvalidDataException($"In {GameRecords.FileName} fehlt die Werkbank {bench}.");
        return [.. Parts(item, needs, ids, game), .. conditions, ("CNAM", Number(ids[item.Id])), ("BNAM", Number(station.Id)), ("NAM1", BitConverter.GetBytes((ushort)count))];
    }

    /// <summary>Eine Liste von Gegenständen mit Anzahl, als Zutaten oder als Inhalt.</summary>
    private static List<(string, byte[])> Parts(Item item, JsonElement needs, Dictionary<string, uint> ids, GameRecords game)
    {

        var parts = new List<(uint Id, int Count)>();
        foreach (var part in needs.EnumerateObject())
        {
            if (part.Value.ValueKind != JsonValueKind.Number || !part.Value.TryGetInt32(out var amount) || amount is < 1 or > 1000)
            {
                throw Problem(item.Id, $"Bei „{part.Name}“ fehlt eine Anzahl zwischen 1 und 1000.");
            }

            parts.Add((ids.TryGetValue(part.Name, out var own) ? own
                : game.Find(part.Name) is { } found && Holdable.Contains(found.Kind) ? found.Id
                : throw Problem(item.Id, $"Den Gegenstand „{part.Name}“ gibt es weder in Skyrim noch in dieser Datei.{game.Suggest(part.Name)}"), amount));
        }

        // Skyrim erwartet sie nach ihrer Nummer geordnet.
        return [("COCT", Number((uint)parts.Count)), .. parts.OrderBy(part => part.Id).Select(part => ("CNTO", (byte[])[.. Number(part.Id), .. Number((uint)part.Count)]))];
    }

    private static byte[] Plugin(SortedDictionary<string, List<byte[]>> groups, (byte[] Group, int Count)? worlds)
    {
        // Leichte Plugins haben nur Platz für 4096 Nummern, das reicht für keine Welt.
        var flags = worlds is null ? 0x200u : 0;
        var header = new byte[12];
        BinaryPrimitives.WriteSingleLittleEndian(header, 1.7f);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), (uint)(groups.Count + groups.Values.Sum(records => records.Count) + (worlds?.Count ?? 0)));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), worlds is null ? FirstId + IdCount : 0xFF_FFFF);
        using var file = new MemoryStream();
        file.Write(Record("TES4", 0, RecordVersion, [("HEDR", header), ("CNAM", Ascii("NordCore")), ("MAST", Ascii(GameRecords.FileName)), ("DATA", new byte[8])], flags));
        foreach (var (kind, records) in groups)
        {
            file.Write("GRUP"u8);
            file.Write(Number((uint)(24 + records.Sum(record => record.Length))));
            file.Write(Encoding.ASCII.GetBytes(kind));
            file.Write(new byte[12]);
            records.ForEach(record => file.Write(record));
        }

        file.Write(worlds?.Group ?? []);

        return file.ToArray();
    }

    internal static byte[] Record(string kind, uint id, ushort version, List<(string Type, byte[] Data)> fields, uint flags = 0)
    {
        using var data = new MemoryStream();
        foreach (var (type, content) in fields)
        {
            if (content.Length > ushort.MaxValue)
            {
                data.Write("XXXX"u8);
                data.Write(BitConverter.GetBytes((ushort)4));
                data.Write(Number((uint)content.Length));
            }

            data.Write(Encoding.ASCII.GetBytes(type));
            data.Write(BitConverter.GetBytes(content.Length > ushort.MaxValue ? (ushort)0 : (ushort)content.Length));
            data.Write(content);
        }

        return [.. Encoding.ASCII.GetBytes(kind), .. Number((uint)data.Length), .. Number(flags), .. Number(id), .. new byte[4],
            .. BitConverter.GetBytes(version), .. new byte[2], .. data.ToArray()];
    }

    private static byte[] Number(uint value) => BitConverter.GetBytes(value);

    internal static byte[] Ascii(string text) => [.. Encoding.ASCII.GetBytes(text), 0];

    // Skyrims eigene deutsche Texte sind UTF-8.
    internal static byte[] Utf8(string text) => [.. Encoding.UTF8.GetBytes(text.Replace("\0", "")), 0];
}
