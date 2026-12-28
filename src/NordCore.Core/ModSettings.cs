using System.Globalization;
using System.Text.Json;

namespace NordCore.Core;

public enum ModSettingKind
{
    Switch,
    Number,
    Text,
    Choice,
    Key,
}

/// <summary>Eine Einstellung aus der mod.json einer .skmod. Werte sind bool, double oder string.</summary>
/// <param name="Id">So heißt sie im Skript.</param>
/// <param name="Whole">Nur ganze Zahlen.</param>
/// <param name="Options">Die erlaubten Werte bei Choice.</param>
public sealed record ModSetting(
    string Id, string Name, string? Hint, ModSettingKind Kind, object Default, double Min, double Max, double Step, bool Whole, IReadOnlyList<string> Options)
{
    /// <summary>Größer darf keine Zahl sein, damit sie überall gleich geschrieben wird.</summary>
    internal const double Limit = 1_000_000_000_000;

    /// <summary>Der Wert in der Form, wie ihn diese Einstellung annimmt, sonst null.</summary>
    public object? Accept(object? value) => (Kind, value) switch
    {
        (ModSettingKind.Switch, bool) => value,
        (ModSettingKind.Number, double number) when number >= Min && number <= Max && (!Whole || number == Math.Floor(number)) => value,
        (ModSettingKind.Text, string { Length: <= 1000 }) => value,
        (ModSettingKind.Choice, string text) when Options.Contains(text) => value,
        (ModSettingKind.Key, string text) => ModKeys.Find(text)?.Name,
        _ => null,
    };

    /// <summary>Liest eine eingetippte Zahl, mit Komma oder Punkt. Null, wenn sie nicht erlaubt ist.</summary>
    public double? ParseNumber(string text) => double.TryParse(
        text.Trim().Replace(',', '.'), Whole ? NumberStyles.AllowLeadingSign : NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
        CultureInfo.InvariantCulture, out var number) ? (double?)Accept(number) : null;
}

/// <summary>Liest „settings“ aus der mod.json. Beschrieben in docs/skmod.md, der Spielteil prüft dasselbe in settings.rs.</summary>
internal static class ModSettings
{
    private static readonly string[] Known = ["value", "name", "hint", "min", "max", "step", "options", "key"];

    /// <exception cref="InvalidDataException">Die Meldung nennt die Einstellung und was dort hilft.</exception>
    public static IReadOnlyList<ModSetting> Read(JsonElement manifest)
    {
        if (!manifest.TryGetProperty("settings", out var settings))
        {
            return [];
        }

        return settings.ValueKind == JsonValueKind.Object ? settings.EnumerateObject().Select(Read).ToList()
            : throw new InvalidDataException("Die Angabe „settings“ in der mod.json gehört in geschweifte Klammern, zum Beispiel { \"gold\": 10 }.");
    }

    /// <summary>Der Wert als bool, double oder string, sonst null.</summary>
    public static object? ValueOf(JsonElement json) => json.ValueKind switch
    {
        JsonValueKind.True or JsonValueKind.False => json.GetBoolean(),
        JsonValueKind.Number => json.GetDouble(),
        JsonValueKind.String => json.GetString(),
        _ => null,
    };

    private static ModSetting Read(JsonProperty property)
    {
        var id = property.Name;
        InvalidDataException Problem(string text) => new($"mod.json, Einstellung „{id}“: {text}");

        var json = property.Value;
        var detailed = json.ValueKind == JsonValueKind.Object;
        if (detailed && json.EnumerateObject().Select(item => item.Name).FirstOrDefault(name => !Known.Contains(name)) is { } wrong)
        {
            throw Problem($"„{wrong}“ gibt es nicht. Möglich sind: {string.Join(", ", Known)}.");
        }

        JsonElement? Get(string key) => detailed && json.TryGetProperty(key, out var item) ? item : null;
        string? Text(string key) => Get(key) is not { } item ? null
            : item.ValueKind == JsonValueKind.String ? item.GetString() : throw Problem($"„{key}“ muss ein Text sein.");
        JsonElement? Number(string key) => Get(key) is not { } item ? null
            : item.ValueKind == JsonValueKind.Number && Math.Abs(item.GetDouble()) <= ModSetting.Limit ? item : throw Problem($"„{key}“ muss eine Zahl sein.");

        var source = detailed ? Get("value") ?? throw Problem("Hier fehlt „value“, der Wert, der am Anfang gilt.") : json;
        var value = ValueOf(source) ?? throw Problem("Der Wert muss eine Zahl, ein Text oder true/false sein.");
        var (min, max, step) = (Number("min"), Number("max"), Number("step"));
        var options = new List<string>();
        if (Get("options") is { } list)
        {
            options = list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0 && list.EnumerateArray().All(item => item.ValueKind == JsonValueKind.String)
                ? list.EnumerateArray().Select(item => item.GetString()!).ToList() : throw Problem("„options“ muss eine Liste von Texten sein, zum Beispiel [\"leicht\", \"schwer\"].");
        }

        var isKey = Get("key") is { } key && (key.ValueKind is JsonValueKind.True or JsonValueKind.False ? key.GetBoolean() : throw Problem("„key“ muss true oder false sein."));
        if (value is not double && (min ?? max ?? step) is not null)
        {
            throw Problem("„min“, „max“ und „step“ gibt es nur bei Zahlen.");
        }

        if (value is not string && (options.Count > 0 || isKey))
        {
            throw Problem("„options“ und „key“ gibt es nur bei Texten.");
        }

        if (step is { } size && size.GetDouble() <= 0)
        {
            throw Problem("„step“ muss größer als 0 sein.");
        }

        var kind = value switch
        {
            bool => ModSettingKind.Switch,
            double => ModSettingKind.Number,
            _ => isKey ? ModSettingKind.Key : options.Count > 0 ? ModSettingKind.Choice : ModSettingKind.Text,
        };
        // 1 ist eine ganze Zahl, 1.0 nicht.
        var whole = kind == ModSettingKind.Number && new[] { source, min, max, step }.OfType<JsonElement>().All(number => number.TryGetInt64(out _));
        var setting = new ModSetting(
            id, Text("name") is { } name && name.Trim().Length > 0 ? name.Trim() : id, Text("hint"), kind, value, min?.GetDouble() ?? -ModSetting.Limit, max?.GetDouble() ?? ModSetting.Limit,
            step?.GetDouble() ?? (whole ? 1 : 0.1), whole, options);
        return setting with
        {
            Default = setting.Accept(value) ?? throw Problem(kind switch
            {
                ModSettingKind.Number => "Der Wert liegt nicht zwischen „min“ und „max“.",
                ModSettingKind.Choice => "Der Wert steht nicht in „options“.",
                ModSettingKind.Key => $"Die Taste „{value}“ kennt NordCore nicht. Möglich sind A bis Z, 0 bis 9, F1 bis F12 und einige mehr, siehe Anleitung.",
                _ => "Der Text ist zu lang.",
            }),
        };
    }
}

/// <summary>Die Tasten, auf die Skripte warten können. Dieselben wie in runtime/src/keys.rs.</summary>
public static class ModKeys
{
    public sealed record Key(string Name, string Label)
    {
        public override string ToString() => Label;
    }

    public static IReadOnlyList<Key> All { get; } =
    [
        .. "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789".Select(letter => new Key(letter.ToString(), letter.ToString())),
        .. Enumerable.Range(1, 12).Select(number => new Key($"F{number}", $"F{number}")),
        .. Enumerable.Range(0, 10).Select(number => new Key($"Num{number}", $"Ziffernblock {number}")),
        new("Space", "Leertaste"), new("Tab", "Tabulator"), new("Enter", "Eingabe"), new("Backspace", "Rücktaste"), new("Insert", "Einfg"), new("Delete", "Entf"),
        new("Home", "Pos1"), new("End", "Ende"), new("PageUp", "Bild auf"), new("PageDown", "Bild ab"), new("Left", "Pfeil links"), new("Up", "Pfeil hoch"),
        new("Right", "Pfeil rechts"), new("Down", "Pfeil runter"), new("Mouse4", "Maustaste 4"), new("Mouse5", "Maustaste 5"),
    ];

    public static Key? Find(string name) => All.FirstOrDefault(key => key.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}
