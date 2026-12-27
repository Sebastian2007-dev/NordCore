using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace NordCore.Core;

/// <summary>Eine Datei, auf die sich eine Regel bezieht. Constraint schränkt ein, wann sie als vorhanden gilt.</summary>
internal sealed record RuleFile(string Name, string? Display, string? Condition, string? Constraint, string? Link = null);

/// <summary>Ein Hinweis der Regelliste. Kind ist say, warn oder error.</summary>
internal sealed record RuleMessage(string Kind, string Text, string? Condition);

/// <summary>Ein Plugin mit bekannten Fehlern, erkennbar an der Prüfsumme.</summary>
internal sealed record DirtyPlugin(uint Checksum, string? Condition);

/// <summary>Alles, was die Regelliste über ein Plugin weiß.</summary>
internal sealed record PluginRules(
    string Group, List<RuleFile> After, List<RuleFile> Requires, List<RuleFile> Conflicts,
    List<RuleMessage> Messages, List<DirtyPlugin> Dirty, List<string> Links);

/// <summary>
/// Die Regelliste des LOOT-Projekts (CC0), beschrieben unter https://loot-api.readthedocs.io. Gelesen wird nur,
/// was für Reihenfolge und Hinweise nötig ist.
/// </summary>
internal sealed class LoadOrderRules
{
    public const string DefaultGroup = "default";

    private readonly Dictionary<string, List<YamlMappingNode>> _exact = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(Regex Pattern, YamlMappingNode Node)> _patterns = [];

    /// <summary>Gruppen und die Gruppen, nach denen sie jeweils laden.</summary>
    public Dictionary<string, List<string>> Groups { get; } = new(StringComparer.Ordinal) { [DefaultGroup] = [] };

    public List<RuleMessage> Globals { get; private set; } = [];

    /// <param name="prelude">Gemeinsame Bausteine aller Spiele, sie ersetzen den Abschnitt "prelude".</param>
    /// <exception cref="InvalidDataException">Die Regeln sind nicht lesbar.</exception>
    public static LoadOrderRules Parse(string masterlist, string prelude)
    {
        var rules = new LoadOrderRules();
        try
        {
            var yaml = new YamlStream();
            yaml.Load(new StringReader(InsertPrelude(masterlist, prelude)));
            var root = yaml.Documents.Count == 1 ? yaml.Documents[0].RootNode as YamlMappingNode : null;
            if (root is null || Find(root, "plugins") is not YamlSequenceNode plugins)
            {
                throw new InvalidDataException("Die Regeln für die Ladereihenfolge sind unvollständig.");
            }

            rules.Globals = Messages(root, "globals");
            foreach (var group in Items(root, "groups").OfType<YamlMappingNode>())
            {
                if (Text(group, "name") is { } name)
                {
                    rules.Groups[name] = [.. rules.Groups.GetValueOrDefault(name) ?? [], .. Items(group, "after").Select(node => node.ToString())];
                }
            }

            foreach (var plugin in plugins.OfType<YamlMappingNode>())
            {
                if (Text(plugin, "name") is not { } name)
                {
                    continue;
                }

                if (RuleCondition.IsPattern(name))
                {
                    if (RuleCondition.CreatePattern(name) is { } pattern)
                    {
                        rules._patterns.Add((pattern, plugin));
                    }
                }
                else if (!rules._exact.TryAdd(name, [plugin]))
                {
                    rules._exact[name].Add(plugin);
                }
            }

            return rules;
        }
        catch (YamlException e)
        {
            throw new InvalidDataException($"Die Regeln für die Ladereihenfolge sind nicht lesbar: {e.Message}", e);
        }
    }

    public PluginRules For(string plugin)
    {
        var nodes = (_exact.GetValueOrDefault(plugin) ?? []).Concat(_patterns.Where(item => item.Pattern.IsMatch(plugin)).Select(item => item.Node)).ToList();
        var group = nodes.Select(node => Text(node, "group")).FirstOrDefault(name => name is not null);
        return new PluginRules(
            group is not null && Groups.ContainsKey(group) ? group : DefaultGroup,
            Files(nodes, "after"), Files(nodes, "req"), Files(nodes, "inc"),
            nodes.SelectMany(node => Messages(node, "msg")).ToList(),
            nodes.SelectMany(node => Items(node, "dirty")).OfType<YamlMappingNode>().SelectMany(Dirty).ToList(),
            nodes.SelectMany(node => Items(node, "url")).Select(node => node is YamlMappingNode map ? Text(map, "link") : (node as YamlScalarNode)?.Value).OfType<string>().ToList());
    }

    private static IEnumerable<DirtyPlugin> Dirty(YamlMappingNode node)
    {
        if (Text(node, "crc") is { } crc && crc.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(crc[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var checksum))
        {
            yield return new DirtyPlugin(checksum, Text(node, "condition"));
        }
    }

    private static List<RuleFile> Files(List<YamlMappingNode> nodes, string key) => nodes.SelectMany(node => Items(node, key)).Select(node => node switch
    {
        YamlScalarNode { Value: { } name } => new RuleFile(name, null, null, null),
        YamlMappingNode map when Text(map, "name") is { } name =>
            new RuleFile(name, Text(map, "display") is { } display ? Plain(display) : null, Text(map, "condition"), Text(map, "constraint"),
                LinkIn(Text(map, "display"))),
        _ => null,
    }).OfType<RuleFile>().Distinct().ToList();

    private static List<RuleMessage> Messages(YamlMappingNode node, string key) => Items(node, key).OfType<YamlMappingNode>()
        .Select(message => new RuleMessage(Text(message, "type") ?? "say", ContentOf(message), Text(message, "condition")))
        .Where(message => message.Text.Length > 0).ToList();

    private static string ContentOf(YamlMappingNode message)
    {
        var content = Find(message, "content");
        var text = content is YamlSequenceNode list
            ? new[] { "de", "en" }.Select(language => list.OfType<YamlMappingNode>().FirstOrDefault(item => Text(item, "lang") == language))
                .FirstOrDefault(item => item is not null) is { } best ? Text(best, "text") : null
            : (content as YamlScalarNode)?.Value;
        foreach (var (index, sub) in Items(message, "subs").Index())
        {
            text = text?.Replace($"{{{index}}}", sub.ToString());
        }

        return Plain(text ?? "");
    }

    private static string? LinkIn(string? markdown) =>
        Regex.Match(markdown ?? "", @"\]\((https?://[^)\s]+)") is { Success: true } match ? match.Groups[1].Value : null;

    // Die Texte sind Markdown, gezeigt werden sie als einfacher Text.
    private static string Plain(string markdown)
    {
        var text = Regex.Replace(markdown, @"\[([^\]]*)\]\([^)]*\)", "$1");
        text = Regex.Replace(text, @"\*\*|`|<br ?/?>|\\(?=[_*\[\]])", "");
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    // Die Bausteine werden nur über Anker verwendet, deshalb genügt es, sie eingerückt einzusetzen.
    private static string InsertPrelude(string masterlist, string prelude)
    {
        var lines = masterlist.ReplaceLineEndings("\n").Split('\n');
        var start = Array.FindIndex(lines, line => line.StartsWith("prelude:", StringComparison.Ordinal));
        if (start < 0)
        {
            return masterlist;
        }

        var end = Array.FindIndex(lines, start + 1, line => line.Length > 0 && !char.IsWhiteSpace(line[0]) && line[0] != '#');
        var text = new StringBuilder();
        text.AppendJoin('\n', lines.Take(start)).Append("\nprelude:\n");
        foreach (var line in prelude.ReplaceLineEndings("\n").Split('\n'))
        {
            text.Append("  ").Append(line).Append('\n');
        }

        return text.AppendJoin('\n', lines.Skip(end < 0 ? lines.Length : end)).ToString();
    }

    private static IEnumerable<YamlNode> Items(YamlMappingNode node, string key) => Find(node, key) as YamlSequenceNode ?? Enumerable.Empty<YamlNode>();

    private static string? Text(YamlMappingNode node, string key) => (Find(node, key) as YamlScalarNode)?.Value;

    // "<<" übernimmt die Felder eines Bausteins, eigene Felder gehen vor.
    private static YamlNode? Find(YamlMappingNode node, string key, int depth = 0)
    {
        if (node.Children.TryGetValue(new YamlScalarNode(key), out var value))
        {
            return value;
        }

        if (depth > 8 || !node.Children.TryGetValue(new YamlScalarNode("<<"), out var merged))
        {
            return null;
        }

        return (merged is YamlSequenceNode list ? list.Children : [merged]).OfType<YamlMappingNode>()
            .Select(item => Find(item, key, depth + 1)).FirstOrDefault(item => item is not null);
    }
}
