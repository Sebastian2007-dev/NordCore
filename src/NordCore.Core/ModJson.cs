using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>Liest die Listen einer .skmod, also items.json und animations.json.</summary>
internal static partial class ModJson
{
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{1,79}$")]
    private static partial Regex ValidId();

    /// <summary>Alle Einträge mit ihrer „id“. Jede ist gültig und kommt nur einmal vor.</summary>
    /// <exception cref="InvalidDataException">Die Meldung nennt die Stelle und was dort hilft.</exception>
    public static List<(string Id, JsonElement Json)> List(byte[] json, string file)
    {
        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(Encoding.UTF8.GetString(json).TrimStart('\uFEFF'));
            root = document.RootElement.Clone();
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"Die {file} ist fehlerhaft, Zeile {e.LineNumber + 1}. Oft fehlt dort oder davor ein Komma oder ein Anführungszeichen.");
        }

        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
        {
            throw new InvalidDataException($"Die {file} muss eine Liste sein: [ {{ … }}, {{ … }} ].");
        }

        var items = new List<(string, JsonElement)>();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (index, item) in root.EnumerateArray().Index())
        {
            InvalidDataException Problem(string place, string text) => new($"{file}, „{place}“: {text}");
            var place = $"Nummer {index + 1}";
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw Problem(place, "Hier fehlen die geschweiften Klammern.");
            }

            var id = Required(item, "id") ?? throw Problem(place, "Die Angabe „id“ fehlt.");
            if (!ValidId().IsMatch(id))
            {
                throw Problem(id, "Die „id“ darf nur aus Buchstaben ohne Umlaute, Ziffern und _ bestehen und beginnt mit einem Buchstaben.");
            }

            if (!known.Add(id))
            {
                throw Problem(id, "Diese „id“ gibt es zweimal.");
            }

            items.Add((id, item));
        }

        return items;
    }

    /// <summary>Ein nicht leerer Text oder null.</summary>
    public static string? Required(JsonElement item, string key) =>
        item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && value.GetString()!.Trim() is { Length: > 0 } text ? text : null;
}
