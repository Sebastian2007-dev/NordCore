namespace NordCore.Core;

/// <summary>Trägt Plugins in Skyrims Plugins.txt ein. Zeilen, die nicht von NordCore stammen, bleiben stehen.</summary>
internal static class PluginList
{
    public static void Update(string file, IEnumerable<string> previous, IReadOnlyList<string> enabled)
    {
        var managed = previous.Concat(enabled).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var old = File.Exists(file) ? File.ReadAllText(file, ModPlugin.Encoding) : "";
        var lines = old.Split('\n').Select(line => line.TrimEnd('\r'))
            .Where(line => !managed.Contains(line.Trim().TrimStart('*'))).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        lines.AddRange(enabled.Select(plugin => "*" + plugin));
        if (managed.Count == 0)
        {
            return;
        }

        var text = string.Concat(lines.Select(line => line + "\r\n"));
        if (text != old)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temp = file + ".nordcore-tmp";
            File.WriteAllText(temp, text, ModPlugin.Encoding);
            File.Move(temp, file, overwrite: true);
        }
    }

    /// <summary>Die Plugins, die in der Datei eingeschaltet sind.</summary>
    public static IReadOnlyList<string> ReadEnabled(string file) => !File.Exists(file) ? [] : File.ReadAllLines(file, ModPlugin.Encoding)
        .Select(line => line.Trim()).Where(line => line.StartsWith('*')).Select(line => line[1..]).ToList();

    /// <summary>Einfache Reihenfolge ohne Regelliste: Master zuerst, sonst in der gegebenen Reihenfolge. Ein Plugin steht immer nach denen, die es braucht.</summary>
    public static List<string> Sort(IEnumerable<ModPlugin> plugins)
    {
        var ordered = plugins.OrderByDescending(plugin => plugin.IsMaster).ToList();
        var byName = ordered.ToLookup(plugin => plugin.Name, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        void Add(ModPlugin plugin)
        {
            if (!seen.Add(plugin.Name))
            {
                return;
            }

            foreach (var master in plugin.Masters.SelectMany(name => byName[name].Take(1)))
            {
                Add(master);
            }

            result.Add(plugin.Name);
        }

        ordered.ForEach(Add);
        return result;
    }
}
