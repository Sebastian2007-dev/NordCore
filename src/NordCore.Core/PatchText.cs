using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>
/// Ein Element aus einem Patch: hkobject, hkparam oder hkcstring. Es enthält entweder weitere Elemente oder Text, den je Zeile ein Stück bildet.
/// </summary>
/// <param name="Key">Woran sich dieselbe Stelle in der alten und der neuen Fassung erkennen lässt, -1 bei Stellen, die der Patch ergänzt oder streicht.</param>
internal sealed record PatchNode(string Tag, string Name, string Class, int Key)
{
    /// <summary>Nur bei Pandora: Das Element nennt eine Stelle. Sie steht dann in <see cref="Name"/>.</summary>
    public bool HasPath { get; init; }

    /// <summary>Nur bei Pandora: ab welchem Zeichen eines Textes die Änderung gilt.</summary>
    public int? Skip { get; init; }

    public List<PatchNode> Items { get; } = [];

    public List<(string Text, int Key)> Lines { get; } = [];

    public string Text => string.Concat(Lines.Select(line => line.Text)).Trim();

    /// <summary>Alles darin als ein Text, um zwei Elemente zu vergleichen.</summary>
    public string Whole => Items.Count == 0 ? $"{Name}={string.Join(' ', Lines.Select(line => line.Text.Trim()))}" : $"{Name}({string.Join(',', Items.Select(item => item.Whole))})";
}

/// <summary>Liest die Textform, in der Nemesis und Pandora Objekte aus Verhaltensdateien beschreiben. Sie stammt vom Programm hkxcmd.</summary>
internal static partial class PatchText
{
    private const int DeepestNesting = 50;

    [GeneratedRegex(@"<!--.*?-->|<(?<end>/?)(?<tag>[A-Za-z]+)(?<attributes>(\s+[\w:]+\s*=\s*(""[^""]*""|'[^']*'))*)\s*(?<empty>/?)>|<\?.*?\?>", RegexOptions.Singleline)]
    private static partial Regex Tag();

    [GeneratedRegex(@"(?<name>[\w:]+)\s*=\s*[""'](?<value>[^""']*)[""']")]
    private static partial Regex Attribute();

    [GeneratedRegex(@"^\s*<!--\s*(?<mark>MOD_CODE\s*~[^~]*~\s*OPEN|ORIGINAL|CLOSE)\s*-->\s*$")]
    private static partial Regex Mark();

    [GeneratedRegex(@"\(([^()]*)\)")]
    private static partial Regex Group();

    /// <summary>
    /// Trennt einen Patch von Nemesis in die Zeilen vor und nach der Änderung. Zeilen, die in beiden vorkommen, tragen dieselbe Nummer, alle anderen -1.
    /// </summary>
    public static (List<(string Text, int Key)> Old, List<(string Text, int Key)> New) Split(string content)
    {
        var (before, after) = (new List<(string, int)>(), new List<(string, int)>());
        var (inNew, inOld) = (false, false);
        foreach (var (number, line) in content.ReplaceLineEndings("\n").TrimStart('\uFEFF').Split('\n').Index())
        {
            var mark = Mark().Match(line).Groups["mark"].Value;
            if (mark != "")
            {
                (inNew, inOld) = (mark[0] == 'M', mark == "ORIGINAL");
                continue;
            }

            if (!inNew)
            {
                before.Add((line, inOld ? -1 : number));
            }

            if (!inOld)
            {
                after.Add((line, inNew ? -1 : number));
            }
        }

        return (before, after);
    }

    /// <summary>Liest alle Elemente der obersten Ebene.</summary>
    /// <exception cref="InvalidDataException">Die Klammerung passt nicht.</exception>
    public static List<PatchNode> Read(IReadOnlyList<(string Text, int Key)> lines)
    {
        var root = new PatchNode("", "", "", -1);
        var open = new Stack<PatchNode>([root]);
        // In einer Zeile können mehrere Elemente beginnen.
        const int perLine = 1000;
        foreach (var (line, key) in lines)
        {
            var (at, count) = (0, 0);
            foreach (Match match in Tag().Matches(line))
            {
                AddText(line[at..match.Index]);
                at = match.Index + match.Length;
                if (match.Groups["tag"] is not { Success: true, Value: var tag })
                {
                    continue;
                }

                if (match.Groups["end"].Length > 0)
                {
                    if (open.Pop().Tag != tag)
                    {
                        throw Damaged();
                    }

                    continue;
                }

                var attributes = Attribute().Matches(match.Groups["attributes"].Value).ToLookup(item => item.Groups["name"].Value, item => WebUtility.HtmlDecode(item.Groups["value"].Value));
                var node = new PatchNode(tag, attributes["name"].FirstOrDefault() ?? attributes["path"].FirstOrDefault() ?? "", attributes["class"].FirstOrDefault() ?? "", Next())
                {
                    HasPath = attributes.Contains("path"),
                    Skip = int.TryParse(attributes["skip"].Concat(attributes["index"]).FirstOrDefault(), out var skip) ? skip : null,
                };
                open.Peek().Items.Add(node);
                if (match.Groups["empty"].Length == 0)
                {
                    open.Push(node);
                    if (open.Count > DeepestNesting)
                    {
                        throw Damaged();
                    }
                }
            }

            AddText(line[at..]);

            int Next() => key < 0 ? -1 : (key * perLine) + Math.Min(count++, perLine - 1);

            void AddText(string text)
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    open.Peek().Lines.Add((WebUtility.HtmlDecode(text), Next()));
                }
            }
        }

        return open.Count == 1 ? root.Items : throw Damaged();
    }

    /// <summary>Die einzelnen Werte einer Liste, wie sie in den Zeilen stehen.</summary>
    public static IEnumerable<(string Text, int Key)> Words(PatchNode node, HavokMember member)
    {
        // Mehrere zusammengehörige Zahlen stehen in Klammern, etwa (0.0 1.0 0.0 0.0).
        var hasBrackets = node.Lines.Any(line => line.Text.Contains('('));
        var groups = member is not { Kind: HavokKind.Value, Format: 'v' } ? 0 : hasBrackets ? member.Size / 16 : member.Size / 4;
        var words = node.Lines.SelectMany(line => Parts(line.Text).Select((word, index) => (word, line.Key < 0 ? -1 : (line.Key * 1000) + index)));
        return groups == 0 ? words : words.Chunk(groups).Select(part => (string.Join(' ', part.Select(item => item.Item1)), part[0].Item2));

        // Ohne Klammern können die Zahlen eines Vektors auch auf mehrere Zeilen verteilt sein.
        IEnumerable<string> Parts(string line) => groups == 0 || !hasBrackets ? line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) : Vectors(line);
    }

    // Manche Mods lassen die Klammern weg, dann gehören je vier Zahlen zusammen.
    private static List<string> Vectors(string text) => text.Contains('(') ? Group().Matches(text).Select(match => match.Value).ToList()
        : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Chunk(4).Select(part => $"({string.Join(' ', part)})").ToList();

    /// <summary>Macht aus dem Text die Bytes einer Zahl.</summary>
    /// <exception cref="InvalidDataException">Das ist keine Zahl und kein bekannter Name.</exception>
    public static byte[] Number(HavokMember member, string text)
    {
        var result = new byte[member.Kind == HavokKind.Word ? 8 : member.Size];
        switch (member.Format)
        {
            case 'f':
                BitConverter.TryWriteBytes(result, Float(text));
                break;
            case 'v':
                var groups = Vectors(text);
                if (groups.Count != result.Length / 16)
                {
                    throw Unknown(text);
                }

                foreach (var (index, group) in groups.Index())
                {
                    foreach (var (part, value) in group.Trim('(', ')').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(4).Index())
                    {
                        BitConverter.TryWriteBytes(result.AsSpan((index * 16) + (part * 4)), Float(value));
                    }
                }

                break;
            default:
                var number = Whole(text, member.Names);
                for (var index = 0; index < Math.Min(result.Length, 8); index++)
                {
                    result[index] = (byte)(number >> (index * 8));
                }

                break;
        }

        return result;
    }

    private static long Whole(string text, HavokEnum? names)
    {
        var result = 0L;
        foreach (var part in text.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            result |= part switch
            {
                "true" => 1,
                "false" => 0,
                _ when long.TryParse(part, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) => number,
                _ when part.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && long.TryParse(part.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var number) => number,
                _ when names?.Items.FirstOrDefault(item => item.Name == part) is { Name: not null } item => item.Value,
                _ => throw Unknown(part),
            };
        }

        return result;
    }

    private static float Float(string text)
    {
        if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return number;
        }

        // So schreibt hkxcmd unendlich und ungültige Zahlen.
        return text.Contains("#INF") ? text[0] == '-' ? float.NegativeInfinity : float.PositiveInfinity
            : text.Contains("#IND") || text.Contains("#QNAN") ? float.NaN : throw Unknown(text);
    }

    public static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static InvalidDataException Unknown(string text) => new($"Den Wert „{text}“ kennt NordCore nicht.");

    private static InvalidDataException Damaged() => new("Ein Patch ist beschädigt.");
}
