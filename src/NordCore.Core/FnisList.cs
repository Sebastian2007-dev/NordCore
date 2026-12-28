using System.Globalization;
using System.Text;

namespace NordCore.Core;

/// <param name="File">Vom Ordner der Figur aus gesehen, etwa „Animations\Mod\Datei.hkx“.</param>
/// <param name="Options">Zum Beispiel „a“ für einmalig oder „o“ für Gegenstände in der Hand.</param>
/// <param name="Blend">Dauer des Übergangs in Sekunden.</param>
internal sealed record FnisMove(string Event, string File, IReadOnlySet<string> Options, IReadOnlyList<string> Objects, float Blend)
{
    public bool Has(string option) => Options.Contains(option);
}

/// <param name="KeepsObjects">Die Gegenstände bleiben über die ganze Folge in der Hand.</param>
internal sealed record FnisSequence(bool KeepsObjects, List<FnisMove> Moves);

/// <param name="Type">Havoks Nummer der Art: 0 Schalter, 3 ganze Zahl, 4 Kommazahl.</param>
internal sealed record FnisVariable(string Name, byte Type, int Value);

/// <summary>
/// Die Liste der Bewegungen einer Mod im Format von FNIS. Einfache Bewegungen und Folgen liegen den Mods fertig bei.
/// Nur was dort fehlt, steht hier einzeln: Möbel, Armhaltungen und Variablen.
/// </summary>
internal sealed class FnisList
{
    private const float DefaultBlend = 0.6f;

    public List<FnisSequence> Furniture { get; } = [];

    public List<FnisMove> Arms { get; } = [];

    public List<FnisVariable> Variables { get; } = [];

    /// <summary>Bewegungen, die in der mitgelieferten Verhaltensdatei stehen müssten.</summary>
    public int Simple { get; private set; }

    /// <summary>Bewegungen zu zweit und Todesstöße.</summary>
    public bool HasPairs { get; private set; }

    /// <summary>Ersatz für Skyrims eigene Bewegungen, zwischen dem Skripte wechseln.</summary>
    public bool HasAlternatives { get; private set; }

    /// <param name="mod">Der Ordner unter „animations“.</param>
    public static FnisList Read(byte[] content, string mod)
    {
        var list = new FnisList();
        FnisSequence? sequence = null;
        // Die Listen stammen oft aus alten Windows-Programmen. Namen bestehen trotzdem fast nur aus einfachen Buchstaben.
        foreach (var line in Encoding.Latin1.GetString(content).Split('\n'))
        {
            var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).TakeWhile(word => word[0] != '\'').ToList();
            var kind = words.Count == 0 ? "" : words[0].ToLowerInvariant();
            if (kind == "animvar" && Variable(words) is { } variable)
            {
                list.Variables.Add(variable);
            }

            list.HasAlternatives |= kind == "aaset";
            if (kind is not ("b" or "o" or "s" or "so" or "fu" or "fuo" or "+" or "ofa" or "pa" or "km" or "ch") || Move(words, mod) is not { } move)
            {
                continue;
            }

            if (kind is "fu" or "fuo")
            {
                sequence = new FnisSequence(kind == "fuo", []);
                list.Furniture.Add(sequence);
            }
            else if (kind != "+")
            {
                sequence = null;
            }

            if (sequence is not null)
            {
                sequence.Moves.Add(move);
            }
            else if (kind == "ofa")
            {
                list.Arms.Add(move);
            }
            else if (kind is "pa" or "km")
            {
                list.HasPairs = true;
            }
            else
            {
                list.Simple++;
            }
        }

        return list;
    }

    private static FnisMove? Move(List<string> words, string mod)
    {
        var options = words.Count > 1 && words[1][0] == '-' ? words[1][1..].Split(',') : [];
        var rest = words.Skip(words.Count > 1 && words[1][0] == '-' ? 2 : 1).ToList();
        if (rest.Count < 2 || !rest[1].EndsWith(".hkx", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // „..\AndereMod\Datei.hkx“ zeigt auf die Bewegung einer anderen Mod.
        var path = new List<string>();
        foreach (var part in $"Animations\\{mod}\\{rest[1].Replace('/', '\\')}".Split('\\'))
        {
            if (part == ".." && path.Count > 1)
            {
                path.RemoveAt(path.Count - 1);
            }
            else if (part is not ("" or "." or ".."))
            {
                path.Add(part);
            }
        }

        var blend = options.Where(option => option.StartsWith('B')).Select(option => Number(option[1..])).FirstOrDefault(value => value is >= 0 and <= 10);
        return new FnisMove(rest[0], string.Join('\\', path), options.ToHashSet(StringComparer.OrdinalIgnoreCase), rest[2..], blend ?? DefaultBlend);
    }

    private static FnisVariable? Variable(List<string> words)
    {
        if (words.Count < 4 || Number(words[3]) is not { } value)
        {
            return null;
        }

        return words[2].ToUpperInvariant() switch
        {
            "BOOL" => new(words[1], 0, value != 0 ? 1 : 0),
            "INT32" => new(words[1], 3, (int)value),
            "REAL" => new(words[1], 4, BitConverter.SingleToInt32Bits(value)),
            _ => null,
        };
    }

    private static float? Number(string text) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value) ? value : null;
}
