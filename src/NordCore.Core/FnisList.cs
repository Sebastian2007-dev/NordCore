using System.Globalization;
using System.Text;

namespace NordCore.Core;

/// <param name="File">Vom Ordner der Figur aus gesehen, etwa „Animations\Mod\Datei.hkx“.</param>
/// <param name="Options">Zum Beispiel „a“ für einmalig oder „o“ für Gegenstände in der Hand.</param>
/// <param name="Blend">Dauer des Übergangs in Sekunden.</param>
internal sealed record FnisMove(string Event, string File, IReadOnlySet<string> Options, IReadOnlyList<string> Objects, float Blend)
{
    /// <summary>Wohin sich die Figur bewegt: je Zeile Zeitpunkt und Verschiebung, wie in Skyrims Bewegungsdaten.</summary>
    public List<string> Shifts { get; } = [];

    /// <summary>Wohin sie sich dreht: je Zeile Zeitpunkt und Drehung als Quaternion.</summary>
    public List<string> Turns { get; } = [];

    /// <summary>„T(Ereignis)/(Zeit)“ in den Optionen.</summary>
    public IReadOnlyList<(string Event, float Time)> Triggers { get; } = Options.Where(option => option[0] is 'T' or 't')
        .Select(option => (Text: option[1..], At: option.LastIndexOf('/') - 1)).Where(option => option.At > 0)
        .Select(option => (Event: option.Text[..option.At], Time: FnisList.Number(option.Text[(option.At + 1)..]))).Where(trigger => trigger.Time is >= 0)
        .Select(trigger => (trigger.Event, trigger.Time!.Value)).OrderBy(trigger => trigger.Value).ToList();

    public bool Has(string option) => Options.Contains(option);
}

/// <param name="KeepsObjects">Die Gegenstände bleiben über die ganze Folge in der Hand.</param>
internal sealed record FnisSequence(bool KeepsObjects, List<FnisMove> Moves);

/// <param name="Type">Havoks Nummer der Art: 0 Schalter, 3 ganze Zahl, 4 Kommazahl.</param>
internal sealed record FnisVariable(string Name, byte Type, int Value);

/// <summary>Eine Bewegung zu zweit.</summary>
/// <param name="Duration">In Sekunden. Null, wenn die Liste sie nicht nennt.</param>
/// <param name="Lead">Was die Hälfte auslöst, die beginnt.</param>
/// <param name="Other">Was die Hälfte des Gegenübers auslöst.</param>
internal sealed record FnisPair(bool IsKill, FnisMove Move, float? Duration, List<(string Event, float Time)> Lead, List<(string Event, float Time)> Other)
{
    /// <summary>„AnimObjectSword/2“ hält das Gegenüber in der Hand, „/1“ oder nichts dahinter die andere Figur.</summary>
    public List<string> Objects(bool isLead) => Move.Objects.Where(name => name.EndsWith("/2") != isLead).Select(name => name.Split('/')[0]).ToList();
}

/// <summary>Ersatz für Skyrims eigene Bewegungen, zwischen dem Skripte wechseln.</summary>
/// <param name="Mod">Der Ordner unter „animations“.</param>
/// <param name="Prefix">So beginnen die Namen der Dateien, dahinter steht eine Nummer: „zac0_mt_idle.hkx“.</param>
internal sealed record FnisAlternatives(string Mod, string Prefix)
{
    /// <summary>Je Gruppe, wie viele Fassungen es gibt.</summary>
    public Dictionary<string, int> Sets { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Ereignisse, die eine Datei statt der ursprünglichen auslöst. Negative Zeiten zählen vom Ende her.</summary>
    public Dictionary<string, List<(string Event, float Time)>> Triggers { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Die Liste der Bewegungen einer Mod im Format von FNIS. Einfache Bewegungen und Folgen liegen den Mods fertig bei.
/// Nur was dort fehlt, steht hier einzeln: Möbel, Armhaltungen, Paare, Variablen und Ersatz für Skyrims Bewegungen.
/// </summary>
internal sealed class FnisList
{
    private const float DefaultBlend = 0.6f;

    public List<FnisSequence> Furniture { get; } = [];

    public List<FnisMove> Arms { get; } = [];

    public List<FnisVariable> Variables { get; } = [];

    /// <summary>Bewegungen, die in der mitgelieferten Verhaltensdatei stehen müssten.</summary>
    public List<FnisMove> Simple { get; } = [];

    /// <summary>Bewegungen zu zweit und Todesstöße.</summary>
    public List<FnisPair> Pairs { get; } = [];

    /// <summary>Bewegungen auf Stühlen, zwischen denen Skyrim zufällig wechselt. Das baut NordCore noch nicht ein.</summary>
    public bool HasChairs { get; private set; }

    /// <summary>Alle Bewegungen, die etwas zurücklegen.</summary>
    public IEnumerable<FnisMove> Moving => Simple.Concat(Furniture.SelectMany(sequence => sequence.Moves)).Concat(Arms).Concat(Pairs.Select(pair => pair.Move))
        .Where(move => move.Shifts.Count + move.Turns.Count > 0);

    public FnisAlternatives Alternatives { get; private set; } = new("", "");

    /// <param name="mod">Der Ordner unter „animations“.</param>
    public static FnisList Read(byte[] content, string mod)
    {
        var list = new FnisList { Alternatives = new FnisAlternatives(mod, "") };
        FnisSequence? sequence = null;
        FnisMove? last = null;
        var isOnChair = false;
        var triggers = new Dictionary<string, List<(string, float)>>(StringComparer.OrdinalIgnoreCase);
        // Die Listen stammen oft aus alten Windows-Programmen. Namen bestehen trotzdem fast nur aus einfachen Buchstaben.
        foreach (var line in Encoding.Latin1.GetString(content).Split('\n'))
        {
            var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).TakeWhile(word => word[0] != '\'').ToList();
            var kind = words.Count == 0 ? "" : words[0].ToLowerInvariant();
            if (kind == "animvar" && Variable(words) is { } variable)
            {
                list.Variables.Add(variable);
            }

            switch (kind)
            {
                case "aaprefix" when words.Count > 1:
                    // Kürzel und Gruppen dürfen in beliebiger Reihenfolge stehen.
                    var named = new FnisAlternatives(mod, words[1]);
                    foreach (var (group, count) in list.Alternatives.Sets)
                    {
                        named.Sets.Add(group, count);
                    }

                    list.Alternatives = named;
                    break;
                case "aaset" when words.Count > 2 && Number(words[2]) is >= 1 and <= AlternateMoves.MostMoves and var number:
                    list.Alternatives.Sets[words[1]] = (int)number;
                    break;
                case "md" or "rd" when last is not null && Path(words) is { } point:
                    (kind == "md" ? last.Shifts : last.Turns).Add(point);
                    break;
                case "t" when words.Count > 3:
                    triggers[words[1]] = words.Skip(2).Chunk(2).Where(pair => pair.Length == 2 && Number(pair[1]) is not null).Select(pair => (pair[0], Number(pair[1])!.Value)).ToList();
                    break;
            }

            if (kind is not ("b" or "o" or "s" or "so" or "fu" or "fuo" or "+" or "ofa" or "pa" or "km" or "ch") || Move(words, mod) is not { } move)
            {
                continue;
            }

            last = move;
            isOnChair = kind == "ch" || (kind == "+" && isOnChair);
            if (isOnChair)
            {
                list.HasChairs = true;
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
                list.Pairs.Add(Pair(kind == "km", move));
            }
            else
            {
                list.Simple.Add(move);
            }
        }

        foreach (var (file, events) in triggers)
        {
            list.Alternatives.Triggers[file] = events;
        }

        return list;
    }

    private static FnisMove? Move(List<string> words, string mod)
    {
        var options = words.Count > 1 && words[1][0] == '-' ? words[1][1..].Split(',', StringSplitOptions.RemoveEmptyEntries) : [];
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

    // „D4.0“ ist die Dauer, „T<Ereignis>/<Zeit>“ ein Auslöser. Beginnt das Ereignis mit „2_“, gehört es zum Gegenüber.
    private static FnisPair Pair(bool isKill, FnisMove move)
    {
        var duration = move.Options.Where(option => option[0] is 'D' or 'd').Select(option => Number(option[1..])).FirstOrDefault(value => value is > 0);
        var triggers = move.Triggers.ToLookup(trigger => !trigger.Event.StartsWith("2_"));
        return new FnisPair(isKill, move, duration, [.. triggers[true]], [.. triggers[false]]);
    }

    // „MD Zeit x y z“ verschiebt, „RD Zeit x y z w“ dreht. „RD Zeit Winkel“ meint Grad um die Hochachse.
    private static string? Path(List<string> words)
    {
        var numbers = words.Skip(1).Select(Number).ToList();
        if (numbers.Contains(null))
        {
            return null;
        }

        if (words[0].Equals("rd", StringComparison.OrdinalIgnoreCase) && numbers.Count == 2)
        {
            var (sin, cos) = MathF.SinCos(numbers[1]!.Value * MathF.PI / 360);
            return string.Create(CultureInfo.InvariantCulture, $"{numbers[0]} 0 0 {sin:0.######} {cos:0.######}");
        }

        return numbers.Count == (words[0].Equals("md", StringComparison.OrdinalIgnoreCase) ? 4 : 5) ? string.Join(' ', words.Skip(1)) : null;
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

    internal static float? Number(string text) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value) ? value : null;
}
