using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>
/// Sorgt dafür, dass Skyrim die Bewegungen aller aktiven Mods kennt: die eigenen aus .skmod und die aus Mods für FNIS, Nemesis und Pandora. Dafür braucht es kein weiteres Programm.
/// </summary>
/// <param name="data">Skyrims Data-Ordner.</param>
internal sealed partial class BehaviorBuilder(string root, string data)
{
    // Steigt, wenn dieselben Mods andere Dateien ergeben sollen.
    private const int Edition = 6;
    private const int CharacterFiles = 48, CharacterBehavior = 184;

    private readonly GeneratedFiles _store = new(root, "behaviors");

    /// <summary>Was beim letzten Bau fehlte, je Mod der Name ihres Animationsordners. Null, solange noch nichts gebaut wurde.</summary>
    public IReadOnlyList<string>? Missing { get; private set; }

    // Der Ordner und die Liste heißen gleich, bei Tieren steht dahinter noch ihre Art.
    [GeneratedRegex(@"^(?<actor>meshes/actors/.+)/animations/(?<mod>[^/]+)/(?<name>FNIS_\k<mod>(_[^/]+)?)_List\.txt$", RegexOptions.IgnoreCase)]
    private static partial Regex List();

    [GeneratedRegex(@"^(?<actor>meshes/actors/.+)/(?<folder>[^/]+)/(?<name>FNIS_[^/]+)_Behavior\.hkx$", RegexOptions.IgnoreCase)]
    private static partial Regex Attached();

    /// <summary>Eine Liste mit Bewegungen im Format von FNIS.</summary>
    private static bool IsList(string target) => List().IsMatch(target);

    /// <summary>Die Datei bringt Bewegungen für FNIS, Nemesis oder Pandora mit.</summary>
    public static bool IsPart(string target) => IsList(target) || BehaviorMods.IsPart(target);

    /// <param name="files">Was im Spiel liegen soll, die wichtigste Mod zuletzt.</param>
    /// <param name="plugins">Die eingeschalteten Plugins. Nur zu ihnen lädt Skyrim auch die Archive.</param>
    /// <exception cref="InvalidDataException">Eine Datei passt nicht. Die Meldung nennt sie.</exception>
    public IReadOnlyList<DeployFile> Build(string profile, IReadOnlyDictionary<string, DeployFile> files, IEnumerable<string> plugins)
    {
        var lists = files.Values.Where(file => PackageOf(file.Target) is not null || IsList(file.Target)).OrderBy(file => file.Target, StringComparer.OrdinalIgnoreCase).ToList();
        // Hier zählt die Reihenfolge der Mods, deshalb bleibt sie, wie sie ist.
        var patches = files.Values.Where(file => BehaviorMods.IsPart(file.Target)).ToList();
        if (lists.Count + patches.Count == 0)
        {
            Missing = [];
            return [];
        }

        var archives = Archives(files, plugins);
        // Die Bewegungen selbst liest niemand, sie dürfen sich also ändern.
        var loose = files.Values.Where(file => file.Target.StartsWith("meshes/actors/", StringComparison.OrdinalIgnoreCase)
            && file.Target.EndsWith(".hkx", StringComparison.OrdinalIgnoreCase) && !file.Target.Contains("/animations/", StringComparison.OrdinalIgnoreCase)).OrderBy(file => file.Target, StringComparer.OrdinalIgnoreCase);
        var fingerprint = GeneratedFiles.Fingerprint([
            $"{Edition}",
            .. lists.Select(file => $"{file.Target}|{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file.Source)))}"),
            .. loose.Concat(patches).Select(file => $"{file.Target}|{file.ModId}"),
            .. archives.Select(archive => $"{archive}|{new FileInfo(archive).Length}|{File.GetLastWriteTimeUtc(archive).Ticks}"),
        ]);
        if (_store.Find(profile, fingerprint) is not { } known)
        {
            _store.Build(profile, fingerprint, (_, output) =>
            {
                var plan = new Plan(files, archives);
                foreach (var list in lists.Where(file => IsList(file.Target)))
                {
                    plan.Add(List().Match(list.Target), File.ReadAllBytes(list.Source));
                }

                var clips = lists.Where(file => !IsList(file.Target)).SelectMany(file => CustomAnimations.ClipsOf(File.ReadAllBytes(file.Source), PackageOf(file.Target)!)).ToList();
                foreach (var (file, content) in plan.Finish(patches, clips))
                {
                    var target = Path.Combine(output, file);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllBytes(target, content);
                }

                return plan.Missing;
            });
            known = _store.Find(profile, fingerprint)!;
        }

        Missing = _store.MissingIn(profile, fingerprint);
        return known;
    }

    private static string? PackageOf(string target) =>
        target.Split('/') is [_, _, var package, _] && target.Equals(SkMod.AnimationsOf(package), StringComparison.OrdinalIgnoreCase) ? package : null;

    // Erst Skyrim, dann je Plugin das Archiv mit demselben Namen.
    private List<string> Archives(IReadOnlyDictionary<string, DeployFile> files, IEnumerable<string> plugins) =>
    [
        Path.Combine(data, "Skyrim - Animations.bsa"),
        .. plugins.Select(plugin => Path.ChangeExtension(plugin, ".bsa")).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => files.TryGetValue(name, out var own) ? own.Source : Path.Combine(data, name)).Where(File.Exists),
    ];

    /// <param name="File">Beschreibt die Figur und zählt ihre Bewegungen auf.</param>
    /// <param name="Behavior">Die Verhaltensdatei der Figur.</param>
    /// <param name="Project">So heißt die Figur in Skyrims Bewegungsdaten.</param>
    private sealed record Character(string File, string Behavior, string Project);

    /// <summary>Sammelt, was in welche Datei gehört, damit jede nur einmal gelesen und geschrieben wird.</summary>
    private sealed class Plan(IReadOnlyDictionary<string, DeployFile> files, List<string> archives)
    {
        private const string Together = "Bewegungen zu zweit";

        private readonly ILookup<string, Match> _attached = files.Keys.Select(file => Attached().Match(file)).Where(match => match.Success)
            .ToLookup(match => $"{match.Groups["actor"]}/{match.Groups["name"]}", StringComparer.OrdinalIgnoreCase);

        // Sucht rückwärts, denn das zuletzt geladene Archiv gewinnt.
        private readonly List<GameArchives> _readers = archives.Reverse<string>().Select(archive => new GameArchives([archive])).ToList();
        private readonly Dictionary<string, List<Character>> _characters = new(StringComparer.OrdinalIgnoreCase);
        private readonly SortedDictionary<string, List<string>> _links = new(StringComparer.OrdinalIgnoreCase);
        private readonly SortedDictionary<string, List<string>> _names = new(StringComparer.OrdinalIgnoreCase);
        private readonly SortedDictionary<string, List<FnisVariable>> _variables = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(string Mod, FnisList List)> _moves = [];
        private readonly List<(string Mod, string Project, string Clip, FnisMove Move)> _paths = [];
        private readonly List<FnisAlternatives> _alternatives = [];
        private readonly List<(string Mod, List<FnisPair> Pairs)> _pairs = [];
        private static readonly string[] Humans = ["DefaultMale", "DefaultFemale"];

        // Welche Dateien Skyrim bei welchen Ereignissen laden soll.
        private readonly List<(string Mod, List<string> Events, List<string> Files)> _loads = [];

        private bool _hasLists;

        public List<string> Missing { get; } = [];

        private void Miss(string mod, string? part = null, string? reason = null)
        {
            var text = part is null ? mod : $"{mod} ({part})";
            if (!Missing.Contains(text))
            {
                Missing.Add(text);
            }

            if (reason is not null)
            {
                Log.Write($"Animationen von {mod} nicht eingebaut: {reason}");
            }
        }

        public void Add(Match file, byte[] content)
        {
            var (actor, mod) = (file.Groups["actor"].Value, file.Groups["mod"].Value);
            var list = FnisList.Read(content, mod);
            _hasLists = true;
            var characters = CharactersOf(actor);
            var isHuman = $"{actor}/".Equals(BehaviorPatch.Folder, StringComparison.OrdinalIgnoreCase);
            if (isHuman)
            {
                var made = list.Furniture.Concat(list.Chairs).SelectMany(sequence => sequence.Moves).Concat(list.Arms).Select(move => (Clip: FnisPatch.NameOf(mod, move), Move: move))
                    .Concat(list.Pairs.SelectMany(pair => PairedMoves.ClipsOf(pair).Select(clip => (Clip: clip, pair.Move))));
                _paths.AddRange(made.Where(item => list.Moving.Contains(item.Move)).SelectMany(item => characters.Select(owner => (mod, owner.Project, item.Clip, item.Move))));
            }

            if (list.Pairs.Count > 0)
            {
                if (isHuman)
                {
                    _pairs.Add((mod, list.Pairs));
                }
                else
                {
                    Miss(mod, Together);
                }
            }

            if (list.Alternatives.Sets.Count > 0)
            {
                if (isHuman)
                {
                    _alternatives.Add(list.Alternatives);
                }
                else
                {
                    Miss(mod, "Ersatz für Skyrims Bewegungen");
                }
            }

            if (list.Furniture.Count + list.Chairs.Count + list.Arms.Count > 0)
            {
                if (isHuman)
                {
                    _moves.Add((mod, list));
                }
                else
                {
                    Miss(mod, "Möbel und Armhaltungen");
                }
            }

            var linked = false;
            foreach (var attached in _attached[$"{actor}/{file.Groups["name"]}"])
            {
                var folder = attached.Groups["folder"].Value;
                var owners = characters.Where(character => folder.Equals(Path.GetFileName(Path.GetDirectoryName(character.Behavior)), StringComparison.OrdinalIgnoreCase)).ToList();
                List<(string Clip, string File)> clips;
                try
                {
                    // Nur was diese Datei wirklich abspielt, muss die Figur kennen.
                    var image = new HavokImage(File.ReadAllBytes(files[attached.Value].Source));
                    clips = image.Objects("hkbClipGenerator").Select(clip => (image.Text(clip + BehaviorPatch.ClipName) ?? "", image.Text(clip + BehaviorPatch.ClipFile) ?? "")).Where(clip => clip.Item2 != "").ToList();
                    BehaviorPatch.Single(image, "hkbBehaviorGraph");
                }
                catch (InvalidDataException e)
                {
                    Miss(mod, null, $"{attached.Value}: {e.Message}");
                    continue;
                }

                foreach (var owner in owners)
                {
                    To(_names, owner.File).AddRange(clips.Select(clip => clip.File));
                    _paths.AddRange(from move in list.Moving from clip in clips where clip.File.Equals(move.File, StringComparison.OrdinalIgnoreCase) select (mod, owner.Project, clip.Clip, move));
                }

                foreach (var behavior in owners.Select(owner => owner.Behavior).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    To(_links, behavior).Add($"{folder}\\{Path.GetFileName(attached.Value)}");
                    To(_variables, behavior).AddRange(list.Variables);
                    linked = true;
                }
            }

            if (!linked && list.Simple.Count > 0)
            {
                Miss(mod, null, $"Zu {file.Value} fehlt die Verhaltensdatei oder die Figur.");
            }
        }

        private static List<T> To<T>(SortedDictionary<string, List<T>> all, string file)
        {
            if (!all.TryGetValue(file, out var list))
            {
                all.Add(file, list = []);
            }

            return list;
        }

        public IEnumerable<(string File, byte[] Content)> Finish(List<DeployFile> patches, List<Clip> clips)
        {
            // Zuerst die Patches, denn sie nennen Objekte nach ihrer Nummer in Skyrims unveränderten Dateien.
            var changed = patches.Count == 0 ? new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
                : new BehaviorMods(_readers[^1]).Build(patches, Read, (mod, reason) => Miss(mod, null, reason));
            // Klappt eine Änderung nicht, bleibt die Datei, wie sie davor war. Eine unpassende Mod hält so nicht alle anderen auf.
            bool ChangeAll(string file, string mod, string? part, Func<byte[], byte[]> change)
            {
                try
                {
                    changed[file] = change(changed.GetValueOrDefault(file) ?? Read(file) ?? throw Lost(file));
                    return true;
                }
                catch (InvalidDataException e)
                {
                    Miss(mod, part, $"{file}: {e.Message}");
                    return false;
                }
            }

            void Change(string file, string mod, string? part, Action<HavokImage> change) => ChangeAll(file, mod, part, content =>
            {
                var image = new HavokImage(content);
                change(image);
                return image.Write();
            });

            foreach (var (mod, list) in _moves)
            {
                if (list.Furniture.Count > 0)
                {
                    Change(BehaviorPatch.Moves, mod, "Möbel", image => FnisPatch.AddFurniture(image, mod, list.Furniture));
                }

                if (list.Chairs.Count > 0)
                {
                    ChangeAll(BehaviorPatch.Moves, mod, "Bewegungen auf Stühlen", content => ChairMoves.Apply(content, mod, list.Chairs));
                }

                if (list.Arms.Count > 0)
                {
                    Change(BehaviorPatch.Moves, mod, "Armhaltungen", image => FnisPatch.AddArms(image, mod, list.Arms));
                }

                _loads.AddRange(list.Furniture.Concat(list.Chairs).Select(sequence => sequence.Moves).Concat(list.Arms.Select(move => new List<FnisMove> { move }))
                    .Select(moves => (mod, moves.Select(move => move.Event).ToList(), moves.Select(move => move.File).Distinct(StringComparer.OrdinalIgnoreCase).ToList())));
                foreach (var character in CharactersOf(BehaviorPatch.Folder.TrimEnd('/')))
                {
                    To(_names, character.File).AddRange(list.Furniture.Concat(list.Chairs).SelectMany(sequence => sequence.Moves).Concat(list.Arms).Select(move => move.File));
                }
            }

            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var added = new List<FnisPair>();
            foreach (var (mod, pairs) in _pairs)
            {
                var own = pairs.Where(pair => known.Add(pair.Move.Event)).ToList();
                if (own.Count < pairs.Count)
                {
                    Miss(mod, Together, "Ein Ereignis gibt es schon in einer anderen Mod oder doppelt.");
                }

                if (own.Count > 0 && ChangeAll(BehaviorPatch.Master, mod, Together, content => PairedMoves.Apply(content, own)))
                {
                    added.AddRange(own);
                    _loads.AddRange(own.SelectMany(pair => PairedMoves.EventsOf(pair).Select(name => (mod, new List<string> { name }, new List<string> { pair.Move.File }))));
                }
            }

            foreach (var character in added.Count > 0 ? CharactersOf(BehaviorPatch.Folder.TrimEnd('/')) : [])
            {
                To(_names, character.File).AddRange(added.Select(pair => pair.Move.File));
            }

            // Skyrim lädt Bewegungen erst, wenn ein Ereignis aus ihrem Satz kommt. Ohne Satz lässt sich ein Möbelstück nicht benutzen und ein Paar nicht spielen.
            foreach (var group in _loads.GroupBy(load => load.Mod))
            {
                ChangeAll(BehaviorMods.Sets, group.Key, "Bewegungssätze", content =>
                {
                    var sets = new MotionSets(Encoding.UTF8.GetString(content));
                    foreach (var (_, events, files) in group)
                    {
                        foreach (var project in Humans)
                        {
                            sets.AddSet(project, events[0] + ".txt", events, files.Select(file => BehaviorPatch.Folder.Replace('/', '\\') + file));
                        }
                    }

                    return Encoding.UTF8.GetBytes(sets.Write());
                });
            }

            foreach (var group in _paths.GroupBy(path => path.Mod))
            {
                ChangeAll(BehaviorMods.Motions, group.Key, "Strecken", content =>
                {
                    var motions = new MotionData(Encoding.UTF8.GetString(content));
                    foreach (var (_, project, clip, move) in group.DistinctBy(path => (path.Project, path.Clip)))
                    {
                        motions.AddPath(project, clip, move.Shifts, move.Turns);
                    }

                    return Encoding.UTF8.GetBytes(motions.Write());
                });
            }

            // Ohne Eintrag in den Bewegungsdaten lehnt Skyrim ein Möbelstück ab, auch wenn die Figur dabei stehen bleibt.
            foreach (var (mod, list) in _moves)
            {
                ChangeAll(BehaviorMods.Motions, mod, "Bewegungsdaten", content =>
                {
                    var motions = new MotionData(Encoding.UTF8.GetString(content));
                    var clips = list.Furniture.Concat(list.Chairs).SelectMany(sequence => sequence.Moves).Concat(list.Arms).Select(move => FnisPatch.NameOf(mod, move)).ToList();
                    foreach (var project in Humans)
                    {
                        motions.AddClips(project, clips);
                    }

                    return Encoding.UTF8.GetBytes(motions.Write());
                });
            }

            foreach (var (file, links) in _links)
            {
                Change(file, Path.GetFileNameWithoutExtension(file), null, image => FnisPatch.Link(image, links));
            }

            foreach (var (file, variables) in _variables.Where(entry => entry.Value.Count > 0))
            {
                Change(file, Path.GetFileNameWithoutExtension(file), "Variablen", image => FnisPatch.AddVariables(image, variables));
            }

            var alternatives = AlternateMoves.Of(_alternatives, (mod, reason) => Miss(mod, "Ersatz für Skyrims Bewegungen", reason));
            foreach (var file in alternatives.Sets.Count == 0 ? [] : BehaviorMods.Files.Where(file => file.StartsWith(BehaviorPatch.Folder + "behaviors/")))
            {
                if ((changed.GetValueOrDefault(file) ?? Read(file)) is not { } content)
                {
                    continue;
                }

                try
                {
                    if (alternatives.Apply(content, move => Has(BehaviorPatch.Folder + move.Replace('\\', '/')), file == BehaviorPatch.Master) is { } result)
                    {
                        changed[file] = result.Content;
                        foreach (var character in CharactersOf(BehaviorPatch.Folder.TrimEnd('/')))
                        {
                            To(_names, character.File).AddRange(result.Files);
                        }
                    }
                }
                catch (InvalidDataException e)
                {
                    Miss(Path.GetFileNameWithoutExtension(file), "Ersatz für Skyrims Bewegungen", $"{file}: {e.Message}");
                }
            }

            if (_hasLists)
            {
                foreach (var (file, content) in FnisScripts.All(alternatives))
                {
                    changed[file] = content;
                }
            }

            foreach (var (file, names) in _names)
            {
                Change(file, Path.GetFileNameWithoutExtension(file), null, image => BehaviorPatch.AddNames(image, BehaviorPatch.Single(image, "hkbCharacterStringData") + BehaviorPatch.AnimationNames, names));
            }

            if (clips.Count > 0)
            {
                foreach (var file in BehaviorPatch.Files)
                {
                    changed[file] = BehaviorPatch.Apply(file, changed.GetValueOrDefault(file) ?? Read(file) ?? throw Lost(file), clips);
                }
            }

            return changed.Select(item => (item.Key, item.Value));
        }

        private static InvalidDataException Lost(string file) => new($"In Skyrim fehlt {Path.GetFileName(file)}. Lass die Spieldateien von Steam überprüfen.");

        // Skyrim findet Figuren über ihre Projektdatei, sie nennt die Beschreibung und die wiederum die Verhaltensdatei.
        private List<Character> CharactersOf(string actor)
        {
            if (_characters.TryGetValue(actor, out var known))
            {
                return known;
            }

            var result = new List<Character>();
            var projects = files.Keys.Concat(_readers.SelectMany(reader => reader.Under(actor + "/"))).Where(file => file.StartsWith(actor + "/", StringComparison.OrdinalIgnoreCase)
                && file.EndsWith(".hkx", StringComparison.OrdinalIgnoreCase) && file.IndexOf('/', actor.Length + 1) < 0).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var project in projects)
            {
                try
                {
                    var image = new HavokImage(Read(project)!);
                    foreach (var item in image.Objects("hkbProjectStringData").SelectMany(texts => image.Items(texts + CharacterFiles, BehaviorPatch.StringSize)))
                    {
                        var file = $"{actor}/{image.Text(item)?.Replace('\\', '/')}";
                        if (Read(file) is { } content && new HavokImage(content) is var character
                            && character.Text(BehaviorPatch.Single(character, "hkbCharacterStringData") + CharacterBehavior) is { } behavior)
                        {
                            result.Add(new Character(file, $"{actor}/{behavior.Replace('\\', '/')}", Path.GetFileNameWithoutExtension(project)));
                        }
                    }
                }
                catch (InvalidDataException e)
                {
                    Log.Write($"Figur übergangen, {project}: {e.Message}");
                }
            }

            return _characters[actor] = result.DistinctBy(character => character.File, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private bool Has(string file) => files.ContainsKey(file) || _readers.Any(reader => reader.Has(file));

        private byte[]? Read(string file) => files.TryGetValue(file, out var own) ? File.ReadAllBytes(own.Source)
            : _readers.Select(reader => Read(reader, file)).FirstOrDefault(found => found is not null);

        private static byte[]? Read(GameArchives archive, string file)
        {
            try
            {
                return archive.Read(file);
            }
            catch (InvalidDataException e)
            {
                Log.Write($"Archiv übergangen: {e.Message}");
                return null;
            }
        }
    }
}
