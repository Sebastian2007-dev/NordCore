using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>
/// Baut die Änderungen von Mods für Nemesis und Pandora in Skyrims Verhaltensdateien ein. Beide Formate ändern einzelne Objekte einer Datei,
/// deshalb lassen sich mehrere Mods vereinen. Passt eine Mod nicht, bleibt sie ganz weg: Halb eingebaut könnte sie das Spiel abstürzen lassen.
/// </summary>
/// <param name="game">Skyrims eigene Animationen. Die Nummern in den Patches gelten nur für diese Dateien.</param>
internal sealed partial class BehaviorMods(GameArchives game)
{
    internal const string Sets = "meshes/animationsetdatasinglefile.txt";
    private const string Motions = "meshes/animationdatasinglefile.txt";
    private const string Human = "meshes/actors/character/";

    // Beide gehören zum jeweiligen Programm und ändern im Spiel nichts, was andere Mods brauchen.
    private static readonly string[] Own = ["nemesis", "pandora"];

    /// <param name="Code">Der Ordner der Mod, zugleich ihr Kürzel.</param>
    /// <param name="Files">Pfad innerhalb dieses Ordners und Ort auf der Platte.</param>
    private sealed record Source(string Code, bool IsForPandora, List<(string Path, string File)> Files);

    /// <param name="IsNew">Legt das ganze Objekt an, statt eines zu ändern.</param>
    /// <param name="Edits">Nur bei Pandora: die Änderungen in der Reihenfolge der Datei.</param>
    private sealed record Patch(Source Mod, string Id, string Class, bool IsNew, PatchNode? Old, PatchNode? Now, List<PandoraEdit>? Edits = null);

    private static readonly Lazy<List<(int First, string Path)>> Numbers = new(() =>
    {
        using var reader = new StreamReader(typeof(BehaviorMods).Assembly.GetManifestResourceStream("NordCore.Core.HavokNumbers.txt")!);
        return reader.ReadToEnd().ReplaceLineEndings("\n").Split('\n').Where(line => line.Length > 0 && line[0] != '#')
            .Select(line => line.Split(' ', 2)).Select(parts => (int.Parse(parts[0]), parts[1])).ToList();
    });

    [GeneratedRegex(@"^(?<engine>nemesis|pandora)_engine/mod/(?<mod>[^/]+)/(?<path>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex InMod();

    [GeneratedRegex(@"^((?<first>_1stperson)/)?(?<file>[^/]+)/(?<id>#[^/]+)\.txt$", RegexOptions.IgnoreCase)]
    private static partial Regex ObjectFile();

    [GeneratedRegex(@"^animationdata[^/]*/(?<project>[^/]+)/(?<file>[^/]+\.txt)$", RegexOptions.IgnoreCase)]
    private static partial Regex MotionFile();

    [GeneratedRegex(@"^animationsetdata[^/]*/((?<project>[^/]+)/)?(?<file>[^/]+\.txt)$", RegexOptions.IgnoreCase)]
    private static partial Regex SetFile();

    [GeneratedRegex(@"^(patches/(?<file>[^/]+)\.xml|animdata/(?<clips>[^/]+)\.txt|(?<native>native)/.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex PandoraFile();

    /// <summary>Skyrims Verhaltens- und Figurendateien.</summary>
    public static IEnumerable<string> Files => Numbers.Value.Select(item => item.Path);

    /// <summary>Die Datei gehört zu einer Mod für Nemesis oder Pandora.</summary>
    public static bool IsPart(string target) => InMod().IsMatch(target);

    /// <param name="files">Alle Dateien der aktiven Mods, die wichtigste Mod zuletzt.</param>
    /// <param name="read">Liest eine Datei so, wie das Spiel sie sieht.</param>
    /// <param name="miss">Bekommt das Kürzel einer Mod, die nicht passt, und den Grund.</param>
    /// <returns>Die geänderten Dateien.</returns>
    public Dictionary<string, byte[]> Build(IEnumerable<DeployFile> files, Func<string, byte[]?> read, Action<string, string> miss)
    {
        var mods = Collect(files);
        var done = new Dictionary<string, (HashSet<Source> Mods, byte[] Content)>(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            var failed = new ConcurrentDictionary<Source, string>();
            var patches = mods.AsParallel().AsOrdered().SelectMany(mod => Try(mod, failed, () => Patches(mod))).ToList();
            var open = patches.GroupBy(patch => patch.File, patch => patch.Patch, StringComparer.OrdinalIgnoreCase)
                .Where(group => !done.TryGetValue(group.Key, out var known) || !known.Mods.SetEquals(group.Select(patch => patch.Mod))).ToList();
            var built = open.AsParallel().Select(group => (File: group.Key, Mods: group.Select(patch => patch.Mod).ToHashSet(), Content: Apply(group.Key, [.. group], failed))).ToList();
            var motions = failed.IsEmpty ? Text(Motions, text => ApplyMotions(text, mods, failed), read) : null;
            var sets = failed.IsEmpty ? Text(Sets, text => ApplySets(text, mods, failed), read) : null;
            foreach (var (file, used, content) in built.Where(item => item.Content is not null))
            {
                done[file] = (used, content!);
            }

            if (failed.IsEmpty)
            {
                var wanted = patches.Select(patch => patch.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var result = done.Where(item => wanted.Contains(item.Key)).ToDictionary(item => item.Key, item => item.Value.Content, StringComparer.OrdinalIgnoreCase);
                foreach (var (file, text) in new[] { (Motions, motions), (Sets, sets) }.Where(item => item.Item2 is not null))
                {
                    result.Add(file, Encoding.UTF8.GetBytes(text!));
                }

                return result;
            }

            foreach (var (mod, reason) in failed.OrderBy(item => item.Key.Code))
            {
                miss(mod.Code, reason);
                mods.Remove(mod);
            }
        }
    }

    private static List<Source> Collect(IEnumerable<DeployFile> files)
    {
        var mods = new List<Source>();
        foreach (var file in files)
        {
            if (InMod().Match(file.Target) is not { Success: true } match || Own.Contains(match.Groups["mod"].Value, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var code = match.Groups["mod"].Value;
            var isForPandora = match.Groups["engine"].Value.Equals("pandora", StringComparison.OrdinalIgnoreCase);
            var mod = mods.FirstOrDefault(item => item.IsForPandora == isForPandora && item.Code.Equals(code, StringComparison.OrdinalIgnoreCase)) ?? new Source(code, isForPandora, []);
            mod.Files.Add((match.Groups["path"].Value, file.Source));
            // Bei gleichem Kürzel zählt der Platz der wichtigsten Mod.
            mods.Remove(mod);
            mods.Add(mod);
        }

        // Manche Mods liegen in beiden Formaten bei, sie sollen nur einmal wirken.
        return mods.Where(mod => mod.IsForPandora || !mods.Any(other => other.IsForPandora && other.Code.Equals(mod.Code, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    private static IReadOnlyList<T> Try<T>(Source mod, ConcurrentDictionary<Source, string> failed, Func<IReadOnlyList<T>> action)
    {
        try
        {
            return action();
        }
        catch (InvalidDataException e)
        {
            failed.TryAdd(mod, e.Message);
            return [];
        }
    }

    private static string? Text(string file, Func<string, string?> change, Func<string, byte[]?> read) => read(file) is { } content ? change(Encoding.UTF8.GetString(content)) : null;

    private List<(string File, Patch Patch)> Patches(Source mod)
    {
        var result = new List<(string, Patch)>();
        foreach (var (path, file) in mod.Files)
        {
            try
            {
                if (ObjectFile().Match(path) is { Success: true } match)
                {
                    var target = Resolve(match.Groups["file"].Value, match.Groups["first"].Success);
                    var id = match.Groups["id"].Value;
                    var (before, after) = PatchText.Split(File.ReadAllText(file));
                    var now = One(after);
                    result.Add((target, new Patch(mod, id, now.Class, id.Contains('$'), id.Contains('$') ? null : One(before), now)));
                }
                else if (PandoraFile().Match(path) is { Success: true } other)
                {
                    if (other.Groups["native"].Success)
                    {
                        throw new InvalidDataException("Die Mod bringt ein Programm mit, das nur in Pandora läuft.");
                    }

                    if (other.Groups["file"].Success)
                    {
                        var target = Resolve(other.Groups["file"].Value, false);
                        result.AddRange(PandoraEdit.Read(File.ReadAllText(file)).Select(part => (target, new Patch(mod, part.Id, part.Class, part.New is not null, null, part.New, part.Edits))));
                    }
                }
            }
            catch (InvalidDataException e)
            {
                throw new InvalidDataException($"{path}: {e.Message}");
            }
        }

        return result;

        static PatchNode One(IReadOnlyList<(string, int)> lines) => PatchText.Read(lines) is [{ Tag: "hkobject" } only] ? only : throw new InvalidDataException("Hier muss genau ein Objekt stehen.");
    }

    /// <summary>Findet zu einem Namen wie „0_master“, „horseproject~horsebehavior“ oder „wolfproject_character“ die Datei in Skyrim.</summary>
    private string Resolve(string name, bool isFirstPerson)
    {
        var (project, file) = name.Split('~', 2) is [var left, var right] ? (left, right) : ("", name);
        const string firstPerson = Human + "_1stperson/";
        isFirstPerson |= project.Equals("_1stperson", StringComparison.OrdinalIgnoreCase) || file.Equals("firstperson", StringComparison.OrdinalIgnoreCase);
        var candidates = Numbers.Value.Select(item => item.Path);
        if (!isFirstPerson && (project != "" || file.EndsWith("_character", StringComparison.OrdinalIgnoreCase)))
        {
            var actor = project != "" ? project : file[..^"_character".Length];
            var folder = game.Under("meshes/actors/").FirstOrDefault(path => Path.GetFileName(path).Equals(actor + ".hkx", StringComparison.OrdinalIgnoreCase)
                && Numbers.Value.All(item => !item.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) ?? throw Unknown();
            var root = folder[..(folder.LastIndexOf('/') + 1)];
            isFirstPerson = root.Equals(firstPerson, StringComparison.OrdinalIgnoreCase);
            // Figuren wie Mann und Frau teilen sich einen Ordner. Welche Beschreibung gemeint ist, sagt dann der Name.
            var inside = candidates.Where(path => path.StartsWith(root, StringComparison.OrdinalIgnoreCase)).ToList();
            candidates = project != "" ? inside : inside.Where(path => path.Contains("/characters", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(path => Path.GetFileNameWithoutExtension(path).Equals(actor, StringComparison.OrdinalIgnoreCase)).Take(1);
            file = project != "" ? file : Path.GetFileNameWithoutExtension(candidates.FirstOrDefault() ?? throw Unknown());
        }

        // Gibt es den Namen mehrfach, ist der Mensch gemeint.
        return candidates.Where(path => Path.GetFileNameWithoutExtension(path).Equals(file, StringComparison.OrdinalIgnoreCase))
            .Where(path => path.StartsWith(firstPerson, StringComparison.OrdinalIgnoreCase) == isFirstPerson)
            .OrderByDescending(path => path.StartsWith(Human, StringComparison.OrdinalIgnoreCase)).FirstOrDefault() ?? throw Unknown();

        InvalidDataException Unknown() => new($"In Skyrim gibt es keine Verhaltensdatei „{name}“.");
    }

    private byte[]? Apply(string file, List<Patch> patches, ConcurrentDictionary<Source, string> failed)
    {
        var content = game.Read(file) ?? throw new InvalidDataException($"In Skyrim fehlt {Path.GetFileName(file)}. Lass die Spieldateien von Steam überprüfen.");
        var merge = new BehaviorMerge(content, Numbers.Value.First(item => item.Path.Equals(file, StringComparison.OrdinalIgnoreCase)).First,
            patches.Where(patch => !patch.IsNew).Select(patch => (patch.Id, patch.Class)).ToList());
        // Neue Objekte zuerst, denn andere verweisen darauf. Danach die Namen, denn aus ihnen ergeben sich die Nummern der Ereignisse.
        Each(patches.Where(patch => patch.IsNew), patch => merge.Add(patch.Id, patch.Class));
        Each(patches.OrderBy(patch => IsNames(patch) ? 0 : 1), patch =>
        {
            if (patch.Edits is { } edits)
            {
                edits.ForEach(edit => merge.Edit(edit));
            }
            else
            {
                merge.Change(merge.Find(patch.Id, patch.Class), patch.Old, patch.Now!);
            }
        });

        try
        {
            return failed.IsEmpty ? merge.Finish() : null;
        }
        catch (InvalidDataException e)
        {
            // Welche Mod die Listen durcheinandergebracht hat, ist hier nicht mehr zu sehen. Die unwichtigste mit Namen geht zuerst.
            failed.TryAdd((patches.FirstOrDefault(IsNames) ?? patches[0]).Mod, $"{Path.GetFileName(file)}: {e.Message}");
            return null;
        }

        void Each(IEnumerable<Patch> all, Action<Patch> action)
        {
            foreach (var patch in all.Where(patch => !failed.ContainsKey(patch.Mod)))
            {
                try
                {
                    action(patch);
                }
                catch (InvalidDataException e)
                {
                    failed.TryAdd(patch.Mod, $"{Path.GetFileName(file)}, {patch.Id}: {e.Message}");
                }
            }
        }

        bool IsNames(Patch patch) => !patch.IsNew && merge.Has(patch.Id) && merge.Find(patch.Id).Type.Name.EndsWith("StringData");
    }

    private static string? ApplyMotions(string text, List<Source> mods, ConcurrentDictionary<Source, string> failed)
    {
        MotionData? data = null;
        foreach (var mod in mods)
        {
            Try<int>(mod, failed, () =>
            {
                foreach (var group in mod.Files.Select(file => (Match: MotionFile().Match(file.Path), file.File)).Where(file => file.Match.Success)
                    .GroupBy(file => file.Match.Groups["project"].Value.Split('~')[0], StringComparer.OrdinalIgnoreCase))
                {
                    (data ??= new MotionData(text)).Apply(group.Key, group.Select(file => (file.Match.Groups["file"].Value, File.ReadAllText(file.File))));
                }

                foreach (var (path, file) in mod.Files)
                {
                    if (PandoraFile().Match(path).Groups["clips"] is { Success: true, Value: var project })
                    {
                        (data ??= new MotionData(text)).AddClips(project, File.ReadLines(file).Select(line => line.Trim()).Where(line => line != ""));
                    }
                }

                return [];
            });
        }

        return data?.Write();
    }

    private static string? ApplySets(string text, List<Source> mods, ConcurrentDictionary<Source, string> failed)
    {
        MotionSets? data = null;
        foreach (var mod in mods)
        {
            Try<int>(mod, failed, () =>
            {
                foreach (var (path, file) in mod.Files)
                {
                    if (SetFile().Match(path) is not { Success: true } match)
                    {
                        continue;
                    }

                    data ??= new MotionSets(text);
                    var (project, name) = (match.Groups["project"], match.Groups["file"].Value);
                    if (project.Value.Contains('~'))
                    {
                        data.Apply(project.Value, name, File.ReadAllText(file));
                    }
                    else
                    {
                        // Die kurze Form von Pandora nennt nur die Bewegungen, die vorgehalten werden sollen.
                        data.AddFiles(project.Success ? project.Value : name, project.Success ? name : null, File.ReadLines(file).Select(line => line.Trim()).Where(line => line != ""));
                    }
                }

                return [];
            });
        }

        return data?.Write();
    }
}
