namespace NordCore.Core;

/// <summary>
/// Ordnet Plugins nach dem Verfahren, das LOOT beschreibt (https://loot.readthedocs.io, "How LOOT Sorts Plugins"):
/// Master, Regeln, Gruppen, dann Überschneidungen. Was danach offen ist, bleibt in der gegebenen Reihenfolge.
/// </summary>
internal static class PluginSorter
{
    public static List<string> Sort(
        IReadOnlyList<ModPlugin> plugins, LoadOrderRules rules, RuleContext context, Func<ModPlugin, PluginContent> contentOf,
        IReadOnlyList<OwnOrderRule>? own = null, Action<OwnOrderRule>? rejected = null)
    {
        own ??= [];
        var masters = plugins.ToLookup(plugin => plugin.IsMaster, plugin => plugin.Name);
        foreach (var rule in own.Where(rule => masters[true].Contains(rule.Plugin, StringComparer.OrdinalIgnoreCase)
            && masters[false].Contains(rule.After, StringComparer.OrdinalIgnoreCase)))
        {
            rejected?.Invoke(rule);
        }

        // Skyrim lädt Master immer zuerst, deshalb werden beide Teile für sich geordnet.
        return plugins.GroupBy(plugin => plugin.IsMaster).OrderByDescending(part => part.Key)
            .SelectMany(part => SortPart(part.ToList(), rules, context, contentOf, own, rejected)).ToList();
    }

    private static IEnumerable<string> SortPart(
        List<ModPlugin> plugins, LoadOrderRules rules, RuleContext context, Func<ModPlugin, PluginContent> contentOf,
        IReadOnlyList<OwnOrderRule> own, Action<OwnOrderRule>? rejected)
    {
        var graph = new Graph(plugins.Count);
        var index = plugins.Index().ToDictionary(item => item.Item.Name, item => item.Index, StringComparer.OrdinalIgnoreCase);
        // Unabhängig von der Eingabe immer gleich vorgehen, sonst entschiede sie, welche Regel bei Widersprüchen gilt.
        var order = Enumerable.Range(0, plugins.Count).OrderBy(i => plugins[i].Name, StringComparer.OrdinalIgnoreCase).ToList();
        var known = plugins.Select(plugin => rules.For(plugin.Name)).ToList();

        void After(int plugin, IEnumerable<string> earlier)
        {
            foreach (var name in earlier)
            {
                if (index.TryGetValue(name, out var other) && other != plugin && !graph.TryAdd(other, plugin))
                {
                    Log.Write($"Widersprüchliche Regel übergangen: {plugins[plugin].Name} nach {name}");
                }
            }
        }

        order.ForEach(i => After(i, plugins[i].Masters));
        // Eigene Regeln gehen der Liste vor, nur an Mastern kommt niemand vorbei.
        foreach (var rule in own)
        {
            if (index.TryGetValue(rule.Plugin, out var plugin) && index.TryGetValue(rule.After, out var earlier) && !graph.TryAdd(earlier, plugin))
            {
                rejected?.Invoke(rule);
            }
        }

        order.ForEach(i => After(i, known[i].Requires.Concat(known[i].After).Where(file => context.IsTrue(file.Condition)).Select(file => file.Name)));

        var members = order.ToLookup(i => known[i].Group, StringComparer.Ordinal);
        foreach (var (earlier, later) in GroupPairs(rules.Groups))
        {
            foreach (var first in members[earlier])
            {
                foreach (var second in members[later])
                {
                    graph.TryAdd(first, second);
                }
            }
        }

        // Wer weniger verändert, lädt später, damit seine Änderungen nicht untergehen.
        var contents = plugins.Select(contentOf).ToList();
        for (var a = 0; a < order.Count; a++)
        {
            for (var b = a + 1; b < order.Count; b++)
            {
                var (one, two) = (contents[order[a]], contents[order[b]]);
                var difference = one.Overrides.Count != two.Overrides.Count && Overlaps(one.Overrides, two.Overrides)
                    ? one.Overrides.Count - two.Overrides.Count
                    : one.Assets.Count != two.Assets.Count && Overlaps(one.Assets, two.Assets)
                        ? one.Assets.Count - two.Assets.Count
                        : 0;
                if (difference != 0)
                {
                    graph.TryAdd(difference > 0 ? order[a] : order[b], difference > 0 ? order[b] : order[a]);
                }
            }
        }

        // Jedes Plugin möglichst weit hinten einfügen, aber vor allen, die nach ihm laden müssen.
        var result = new List<int>();
        for (var i = 0; i < plugins.Count; i++)
        {
            var place = result.FindIndex(later => graph.IsBefore(i, later));
            result.Insert(place < 0 ? result.Count : place, i);
        }

        return result.Select(i => plugins[i].Name);
    }

    private static bool Overlaps<T>(IReadOnlySet<T> a, IReadOnlySet<T> b) => a.Count < b.Count ? a.Any(b.Contains) : b.Any(a.Contains);

    // Alle Paare von Gruppen, die nacheinander laden, auch über Zwischengruppen. Bei Widersprüchen zählt, was zuerst
    // kommt, deshalb wird wie bei LOOT gesucht: Anfangsgruppen mit den längsten Ketten zuerst, die Standardgruppe zuletzt.
    private static List<(string Earlier, string Later)> GroupPairs(Dictionary<string, List<string>> groups)
    {
        var names = groups.Keys.Order(StringComparer.Ordinal).ToList();
        var next = names.ToDictionary(name => name, name => names.Where(later => groups[later].Contains(name)).ToList(), StringComparer.Ordinal);
        var lengths = new Dictionary<string, int>(StringComparer.Ordinal);

        int LengthOf(string name)
        {
            if (!lengths.TryGetValue(name, out var length))
            {
                // Vorbelegt, damit ein Kreis in den Regeln nicht endlos läuft.
                lengths[name] = 0;
                lengths[name] = length = next[name].Select(later => LengthOf(later) + 1).DefaultIfEmpty().Max();
            }

            return length;
        }

        var pairs = new List<(string, string)>();
        void Visit(string name, List<string> path, HashSet<string> seen, bool withDefault)
        {
            seen.Add(name);
            path.Add(name);
            foreach (var later in next[name].Where(later => !path.Contains(later)))
            {
                pairs.AddRange(path.Where(earlier => withDefault || earlier != LoadOrderRules.DefaultGroup).Select(earlier => (earlier, later)));
                if (!seen.Contains(later))
                {
                    Visit(later, path, seen, withDefault);
                }
            }

            path.RemoveAt(path.Count - 1);
        }

        foreach (var start in names.OrderBy(name => groups[name].Count == 0 ? -LengthOf(name) : 1))
        {
            Visit(start, [], new(StringComparer.Ordinal), withDefault: false);
        }

        Visit(LoadOrderRules.DefaultGroup, [], new(StringComparer.Ordinal), withDefault: true);
        return pairs.Distinct().ToList();
    }

    /// <summary>Merkt sich, wer vor wem lädt, einschließlich aller mittelbaren Folgen.</summary>
    private sealed class Graph(int size)
    {
        private readonly ulong[][] _later = Enumerable.Range(0, size).Select(_ => new ulong[(size + 63) / 64]).ToArray();

        public bool IsBefore(int first, int second) => (_later[first][second / 64] >> (second % 64) & 1) != 0;

        /// <summary>Liefert false, wenn die Regel den bisherigen widerspricht. Dann gilt sie nicht.</summary>
        public bool TryAdd(int first, int second)
        {
            if (first == second || IsBefore(second, first))
            {
                return false;
            }

            if (!IsBefore(first, second))
            {
                for (var i = 0; i < size; i++)
                {
                    if (i == first || IsBefore(i, first))
                    {
                        for (var word = 0; word < _later[i].Length; word++)
                        {
                            _later[i][word] |= _later[second][word];
                        }

                        _later[i][second / 64] |= 1UL << (second % 64);
                    }
                }
            }

            return true;
        }
    }
}
