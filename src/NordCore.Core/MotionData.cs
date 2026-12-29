using System.Globalization;
using System.Text;

namespace NordCore.Core;

/// <summary>Liest Zeile für Zeile und achtet darauf, dass jede angekündigte Zeile auch da ist.</summary>
internal sealed class LineReader(IReadOnlyList<string> lines)
{
    private int _at;

    public bool IsDone => _at >= lines.Count;

    public string Next() => IsDone ? throw new InvalidDataException("Die Bewegungsdaten sind unvollständig.") : lines[_at++];

    public List<string> Next(int count)
    {
        if (count < 0 || count > lines.Count - _at)
        {
            throw new InvalidDataException("Die Bewegungsdaten sind unvollständig.");
        }

        return Enumerable.Range(0, count).Select(_ => Next()).ToList();
    }

    public int Number() => int.TryParse(Next(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
        ? number : throw new InvalidDataException("In den Bewegungsdaten steht Text, wo eine Zahl sein muss.");

    public List<string> Counted() => Next(Number());

    public static List<string> Split(string text) => text.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n').ToList();
}

/// <summary>
/// Skyrims animationdatasinglefile.txt: wie weit sich eine Figur bei jeder Bewegung fortbewegt. Zu jeder Figur gehören Clips
/// (Name, Nummer der Strecke, Tempo, Auslöser) und Strecken (Nummer, Dauer, Verschiebung, Drehung).
/// </summary>
internal sealed class MotionData
{
    private sealed class Project(string name)
    {
        public string Name { get; } = name;

        public List<string> Header { get; init; } = [];

        // Je Eintrag alle Zeilen ohne die Leerzeile am Ende.
        public List<List<string>> Clips { get; } = [];

        public List<List<string>>? Paths { get; set; }
    }

    private readonly List<Project> _projects = [];

    /// <exception cref="InvalidDataException">Die Datei ist beschädigt.</exception>
    public MotionData(string text)
    {
        var reader = new LineReader(LineReader.Split(text));
        foreach (var name in reader.Counted())
        {
            var part = new LineReader(reader.Counted());
            var start = part.Next();
            var files = part.Counted();
            var hasPaths = part.Next();
            var project = new Project(name) { Header = [start, $"{files.Count}", .. files, hasPaths] };
            while (!part.IsDone)
            {
                var clip = part.Next(5);
                var events = part.Counted();
                project.Clips.Add([.. clip, $"{events.Count}", .. events]);
                part.Next();
            }

            if (hasPaths == "1")
            {
                project.Paths = [];
                part = new LineReader(reader.Counted());
                while (!part.IsDone)
                {
                    var path = part.Next(2);
                    var (moves, turns) = (part.Counted(), part.Counted());
                    project.Paths.Add([.. path, $"{moves.Count}", .. moves, $"{turns.Count}", .. turns]);
                    part.Next();
                }
            }

            _projects.Add(project);
        }
    }

    private Project Find(string name) => _projects.FirstOrDefault(item => Path.GetFileNameWithoutExtension(item.Name).Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidDataException($"Die Figur „{name}“ steht nicht in Skyrims Bewegungsdaten.");

    /// <summary>Übernimmt die Dateien einer Mod für eine Figur im Format von Nemesis.</summary>
    /// <param name="files">„Name~Nummer.txt“ beschreibt einen Clip, „Nummer.txt“ eine Strecke.</param>
    /// <exception cref="InvalidDataException">Die Figur ist unbekannt oder eine Datei ist beschädigt.</exception>
    public void Apply(string name, IEnumerable<(string Name, string Content)> files)
    {
        var project = Find(name);
        var paths = project.Paths ?? throw new InvalidDataException($"Die Figur „{name}“ hat in Skyrim keine Strecken.");
        // Neue Strecken heißen in der Mod etwa „tkuc$1“ und bekommen hier erst ihre Nummer.
        var next = project.Clips.Select(clip => clip[1]).Concat(paths.Select(path => path[0])).Select(id => int.TryParse(id, out var number) ? number : 0).DefaultIfEmpty().Max() + 1;
        var numbers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (file, content) in files.OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase))
        {
            var lines = PatchText.Split(content).New.Select(line => line.Text.Trim()).Where(line => line != "").ToList();
            if (file.Contains("$header$") || lines.Count == 0)
            {
                continue;
            }

            if (file.Contains('~'))
            {
                if (lines.Count < 6)
                {
                    throw new InvalidDataException($"{file} ist unvollständig.");
                }

                // Hinter der sechsten Zeile stehen nur noch Auslöser. Ihre Anzahl zählen wir selbst, Patches passen sie nicht an.
                Put(project.Clips, [lines[0], Id(lines[1]), .. lines[2..5], $"{lines.Count - 6}", .. lines[6..]], 2);
            }
            else
            {
                var points = lines[1..].Select(line => (Line: line, Count: line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length)).Skip(1).ToList();
                // Eine Verschiebung hat vier Zahlen, eine Drehung fünf.
                var (moves, turns) = (points.Where(point => point.Count == 4).ToList(), points.Where(point => point.Count == 5).ToList());
                if (lines.Count < 2 || moves.Count + turns.Count + points.Count(point => point.Count == 1) != points.Count)
                {
                    throw new InvalidDataException($"{file} ist beschädigt.");
                }

                Put(paths, [Id(lines[0]), lines[1], $"{moves.Count}", .. moves.Select(point => point.Line), $"{turns.Count}", .. turns.Select(point => point.Line)], 1);
            }
        }

        string Id(string id)
        {
            if (!id.Contains('$'))
            {
                return id;
            }

            if (!numbers.TryGetValue(id, out var number))
            {
                numbers.Add(id, number = $"{next++}");
            }

            return number;
        }
    }

    /// <summary>Nennt Skyrim Clips, die noch keine Strecke haben. Die Figur bleibt dabei stehen.</summary>
    /// <exception cref="InvalidDataException">Die Figur ist unbekannt.</exception>
    public void AddClips(string name, IEnumerable<string> clips)
    {
        var known = Find(name).Clips.Select(clip => clip[0]).ToHashSet();
        foreach (var (index, clip) in clips.Where(known.Add).ToList().Index())
        {
            Apply(name, [($"{clip}~new${index}", $"{clip}\nnew${index}\n1\n0\n0\n0"), ($"new${index}", $"new${index}\n1\n1\n1 0 0 0\n1\n1 0 0 0 1")]);
        }
    }

    /// <summary>Trägt ein, wie weit sich die Figur bei einem Clip bewegt und dreht.</summary>
    /// <exception cref="InvalidDataException">Die Figur ist unbekannt.</exception>
    public void AddPath(string name, string clip, IReadOnlyList<string> shifts, IReadOnlyList<string> turns)
    {
        // Die letzte Zeile nennt zugleich die Dauer.
        var end = (shifts.Count > 0 ? shifts : turns)[^1].Split(' ')[0];
        const string id = "new$";
        Apply(name, [($"{clip}~{id}", $"{clip}\n{id}\n1\n0\n0\n0"),
            (id, string.Join('\n', [id, end, .. shifts.DefaultIfEmpty($"{end} 0 0 0"), .. turns.DefaultIfEmpty($"{end} 0 0 0 1")]))]);
    }

    // Die ersten Zeilen sagen, um welchen Eintrag es geht.
    private static void Put(List<List<string>> entries, List<string> entry, int keys)
    {
        var at = entries.FindIndex(item => item.Take(keys).SequenceEqual(entry.Take(keys)));
        if (at < 0)
        {
            entries.Add(entry);
        }
        else
        {
            entries[at] = entry;
        }
    }

    public string Write()
    {
        var result = new StringBuilder();
        Line($"{_projects.Count}");
        _projects.ForEach(project => Line(project.Name));
        foreach (var project in _projects)
        {
            Block(project.Clips, project.Header);
            if (project.Paths is { } paths)
            {
                Block(paths, []);
            }
        }

        return result.ToString();

        void Block(List<List<string>> entries, List<string> header)
        {
            Line($"{header.Count + entries.Sum(entry => entry.Count + 1)}");
            header.ForEach(Line);
            foreach (var entry in entries)
            {
                entry.ForEach(Line);
                Line("");
            }
        }

        void Line(string text) => result.Append(text).Append("\r\n");
    }
}

/// <summary>
/// Skyrims animationsetdatasinglefile.txt: welche Bewegungen und Angriffe eine Figur bei welcher Ausrüstung vorhalten muss.
/// </summary>
internal sealed class MotionSets
{
    private const string Version = "V3";

    /// <param name="Triggers">Ereignisse, bei denen der Satz geladen wird.</param>
    /// <param name="Conditions">Je drei Zeilen: Variable, kleinster und größter Wert.</param>
    /// <param name="Attacks">Je Angriff: Ereignis, Schalter, Clips.</param>
    /// <param name="Files">Je drei Prüfsummen: Ordner, Name und Endung der Bewegung.</param>
    private sealed record Set(string Name, List<string> Triggers, List<string> Conditions, List<string> Attacks, List<string> Files)
    {
        public List<string>[] Parts => [Triggers, Conditions, Attacks, Files];
    }

    // Einträge werden als ein Text verglichen, seine Zeilen trennt dieses Zeichen.
    private const char Break = '\n';

    private readonly List<(string Name, List<Set> Sets)> _projects = [];

    /// <exception cref="InvalidDataException">Die Datei ist beschädigt.</exception>
    public MotionSets(string text)
    {
        var reader = new LineReader(LineReader.Split(text));
        foreach (var name in reader.Counted())
        {
            _projects.Add((name, reader.Counted().Select(set => Read(set, reader)).ToList()));
        }
    }

    private static Set Read(string name, LineReader reader)
    {
        if (reader.Next() != Version)
        {
            throw new InvalidDataException("Diese Fassung der Bewegungssätze ist unbekannt.");
        }

        var triggers = reader.Counted();
        var conditions = Threes();
        var attacks = Enumerable.Range(0, reader.Number()).Select(_ => string.Join(Break, [.. reader.Next(2), .. reader.Counted()])).ToList();
        return new Set(name, triggers, conditions, attacks, Threes());

        List<string> Threes() => Enumerable.Range(0, reader.Number()).Select(_ => string.Join(Break, reader.Next(3))).ToList();
    }

    private List<Set> Find(string name)
    {
        // „DefaultMaleData~DefaultMale“, „DefaultMale“ und „DefaultMale.txt“ meinen dieselbe Figur.
        var wanted = Path.GetFileNameWithoutExtension(name.Split('~')[^1]);
        return _projects.FirstOrDefault(item => Path.GetFileNameWithoutExtension(item.Name.Split('\\')[^1]).Equals(wanted, StringComparison.OrdinalIgnoreCase)).Sets
            ?? throw new InvalidDataException($"Die Figur „{wanted}“ steht nicht in Skyrims Bewegungssätzen.");
    }

    private static Set? Find(List<Set> sets, string name) => sets.FirstOrDefault(set => set.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Übernimmt eine Datei im Format von Nemesis.</summary>
    /// <exception cref="InvalidDataException">Die Figur ist unbekannt oder die Datei beschädigt.</exception>
    public void Apply(string project, string file, string content)
    {
        var sets = Find(project);
        if (file.Contains("$header$"))
        {
            // Neue Sätze bringen ihre eigene Datei mit, das Inhaltsverzeichnis entsteht beim Schreiben.
            return;
        }

        var (before, after) = PatchText.Split(content);
        if (Find(sets, file) is not { } set)
        {
            sets.Add(Read(file, new LineReader(after.Select(line => line.Text.Trim()).Where(line => line != "").ToList())));
            return;
        }

        var old = Lines(before);
        var parts = Sections(old);
        var now = Sections(Lines(after), old, parts);
        foreach (var (target, was, wants) in set.Parts.Zip(parts.Select(part => Entries(part.Kind, old[part.Start..part.End].Select(line => line.Text).ToList())), now))
        {
            // Reihenfolge ist hier egal, es zählt nur, was dazukommt und was wegfällt.
            target.RemoveAll(entry => was.Contains(entry) && !wants.Contains(entry));
            target.AddRange(wants.Where(entry => !was.Contains(entry) && !target.Contains(entry)).ToList());
        }
    }

    private static List<(string Text, int Key)> Lines(List<(string Text, int Key)> lines) => lines.Select(line => (line.Text.Trim(), line.Key)).Where(line => line.Item1 != "").ToList();

    /// <summary>Wo in der alten Fassung die vier Teile stehen, jeweils ohne die Zeile mit der Anzahl.</summary>
    private static (int Kind, int Start, int End)[] Sections(List<(string Text, int Key)> lines)
    {
        var result = new (int, int, int)[4];
        var at = 1;
        for (var kind = 0; kind < 4; kind++)
        {
            var count = Count(at++);
            var start = at;
            for (; count > 0; count--)
            {
                at += kind switch { 0 => 1, 2 => 3 + Count(at + 2), _ => 3 };
            }

            result[kind] = (kind, start, at);
        }

        return at <= lines.Count ? result : throw Damaged();

        int Count(int line) => line < lines.Count && int.TryParse(lines[line].Text, out var number) && number >= 0 ? number : throw Damaged();
    }

    // Die Anzahl vor jedem Teil passen Patches nicht an. Deshalb zeigt nur die alte Fassung, zu welchem Teil eine neue Zeile gehört.
    private static List<string>[] Sections(List<(string Text, int Key)> lines, List<(string Text, int Key)> old, (int Kind, int Start, int End)[] parts)
    {
        var places = old.Index().Where(line => line.Item.Key >= 0).ToDictionary(line => line.Item.Key, line => line.Index);
        var result = parts.Select(_ => new List<string>()).ToArray();
        var at = 0;
        foreach (var (text, key) in lines)
        {
            if (key >= 0)
            {
                at = places[key];
                // Die Anzahl selbst gehört zu keinem Teil.
                if (parts.Any(part => part.Start <= at && at < part.End))
                {
                    result[parts.First(part => part.Start <= at && at < part.End).Kind].Add(text);
                }
            }
            else if (IsCount(at + 1))
            {
                // Ausnahmsweise hat der Patch auch die Anzahl ausgetauscht.
                at++;
            }
            else
            {
                result[parts.Last(part => part.Start - 1 <= at || part.Kind == 0).Kind].Add(text);
            }
        }

        return parts.Select(part => Entries(part.Kind, result[part.Kind])).ToArray();

        bool IsCount(int line) => line < old.Count && old[line].Key < 0 && parts.Any(part => part.Start - 1 == line);
    }

    private static List<string> Entries(int kind, List<string> lines)
    {
        if (kind != 2)
        {
            var size = kind == 0 ? 1 : 3;
            return lines.Count % size == 0 ? lines.Chunk(size).Select(entry => string.Join(Break, entry)).ToList() : throw Damaged();
        }

        var result = new List<string>();
        for (var at = 0; at < lines.Count;)
        {
            if (!StartsAttack(at))
            {
                throw Damaged();
            }

            var entry = new List<string> { lines[at], lines[at + 1] };
            var count = int.Parse(lines[at + 2]);
            for (at += 3; at < lines.Count && (count-- > 0 || !StartsAttack(at)); at++)
            {
                entry.Add(lines[at]);
            }

            result.Add(string.Join(Break, entry));
        }

        return result;

        bool StartsAttack(int line) => line + 2 < lines.Count && int.TryParse(lines[line + 1], out _) && int.TryParse(lines[line + 2], out _);
    }

    /// <summary>Lässt eine Figur zusätzliche Bewegungen vorhalten.</summary>
    /// <param name="set">Name des Satzes oder null für alle.</param>
    /// <param name="files">Pfade ab „meshes“.</param>
    /// <exception cref="InvalidDataException">Die Figur ist unbekannt.</exception>
    public void AddFiles(string project, string? set, IEnumerable<string> files)
    {
        var sets = Find(project);
        var entries = files.Select(file => string.Join(Break, Checksum(Path.GetDirectoryName(file)!), Checksum(Path.GetFileNameWithoutExtension(file)), Hkx)).ToList();
        foreach (var target in set is null ? sets : Find(sets, set) is { } one ? [one] : [])
        {
            target.Files.AddRange(entries.Where(entry => !target.Files.Contains(entry)).Distinct().ToList());
        }
    }

    /// <summary>Legt einen Satz an, den Skyrim bei einem der Ereignisse lädt. Gibt es ihn schon, kommen die Bewegungen dazu.</summary>
    /// <exception cref="InvalidDataException">Die Figur ist unbekannt.</exception>
    public void AddSet(string project, string name, IEnumerable<string> triggers, IEnumerable<string> files)
    {
        var sets = Find(project);
        if (Find(sets, name) is not { } set)
        {
            sets.Add(set = new Set(name, [], [], [], []));
        }

        set.Triggers.AddRange(triggers.Except(set.Triggers, StringComparer.OrdinalIgnoreCase).ToList());
        AddFiles(project, name, files);
    }

    // „hkx“ als Zahl, so steht es bei jeder Bewegung.
    private const string Hkx = "7891816";

    /// <summary>Die Prüfsumme, unter der Skyrim Ordner und Dateien wiederfindet.</summary>
    internal static uint Checksum(string text)
    {
        // Wie CRC-32, nur beginnt Skyrim bei 0 und dreht das Ergebnis nicht um.
        var result = 0u;
        foreach (var value in Encoding.ASCII.GetBytes(text.ToLowerInvariant().Replace('/', '\\')))
        {
            result ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                result = (result & 1) != 0 ? (result >> 1) ^ 0xEDB88320 : result >> 1;
            }
        }

        return result;
    }

    public string Write()
    {
        var result = new StringBuilder();
        List([.. _projects.Select(project => project.Name)]);
        foreach (var (_, sets) in _projects)
        {
            List([.. sets.Select(set => set.Name)]);
            foreach (var set in sets)
            {
                Line(Version);
                List(set.Triggers);
                List(set.Conditions);
                Line($"{set.Attacks.Count}");
                foreach (var attack in set.Attacks.Select(attack => attack.Split(Break)))
                {
                    Line(attack[0]);
                    Line(attack[1]);
                    List(attack[2..]);
                }

                List(set.Files);
            }
        }

        return result.ToString();

        void List(IReadOnlyCollection<string> entries)
        {
            Line($"{entries.Count}");
            foreach (var line in entries.SelectMany(entry => entry.Split(Break)))
            {
                Line(line);
            }
        }

        void Line(string text) => result.Append(text).Append("\r\n");
    }

    private static InvalidDataException Damaged() => new("Ein Bewegungssatz ist beschädigt.");
}
