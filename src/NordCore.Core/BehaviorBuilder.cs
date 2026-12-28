using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>
/// Sorgt dafür, dass Skyrim die Bewegungen aller aktiven Mods kennt: die eigenen aus .skmod und die aus Mods für FNIS. Dafür braucht es kein weiteres Programm.
/// </summary>
/// <param name="data">Skyrims Data-Ordner.</param>
internal sealed partial class BehaviorBuilder(string root, string data)
{
    // Steigt, wenn dieselben Mods andere Dateien ergeben sollen.
    private const int Edition = 2;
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
    public static bool IsList(string target) => List().IsMatch(target);

    /// <param name="files">Was im Spiel liegen soll, einschließlich dessen, was Pandora gebaut hat.</param>
    /// <param name="plugins">Die eingeschalteten Plugins. Nur zu ihnen lädt Skyrim auch die Archive.</param>
    /// <exception cref="InvalidDataException">Eine Datei passt nicht. Die Meldung nennt sie.</exception>
    public IReadOnlyList<DeployFile> Build(string profile, IReadOnlyDictionary<string, DeployFile> files, IEnumerable<string> plugins)
    {
        var lists = files.Values.Where(file => PackageOf(file.Target) is not null || IsList(file.Target)).OrderBy(file => file.Target, StringComparer.OrdinalIgnoreCase).ToList();
        if (lists.Count == 0)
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
            .. loose.Select(file => $"{file.Target}|{file.ModId}"),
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
                foreach (var (file, content) in plan.Finish(clips))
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
    private sealed record Character(string File, string Behavior);

    /// <summary>Sammelt, was in welche Datei gehört, damit jede nur einmal gelesen und geschrieben wird.</summary>
    private sealed class Plan(IReadOnlyDictionary<string, DeployFile> files, List<string> archives)
    {
        private readonly ILookup<string, Match> _attached = files.Keys.Select(file => Attached().Match(file)).Where(match => match.Success)
            .ToLookup(match => $"{match.Groups["actor"]}/{match.Groups["name"]}", StringComparer.OrdinalIgnoreCase);

        // Sucht rückwärts, denn das zuletzt geladene Archiv gewinnt.
        private readonly List<GameArchives> _readers = archives.Reverse<string>().Select(archive => new GameArchives([archive])).ToList();
        private readonly Dictionary<string, List<Character>> _characters = new(StringComparer.OrdinalIgnoreCase);
        private readonly SortedDictionary<string, List<string>> _links = new(StringComparer.OrdinalIgnoreCase);
        private readonly SortedDictionary<string, List<string>> _names = new(StringComparer.OrdinalIgnoreCase);
        private readonly SortedDictionary<string, List<FnisVariable>> _variables = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(string Mod, FnisList List)> _moves = [];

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
            var characters = CharactersOf(actor);
            var isHuman = $"{actor}/".Equals(BehaviorPatch.Folder, StringComparison.OrdinalIgnoreCase);
            if (list.HasPairs)
            {
                Miss(mod, "Bewegungen zu zweit");
            }

            if (list.HasAlternatives)
            {
                Miss(mod, "Ersatz für Skyrims Bewegungen");
            }

            if (list.Furniture.Count + list.Arms.Count > 0)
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
                List<string> names;
                try
                {
                    // Nur was diese Datei wirklich abspielt, muss die Figur kennen.
                    var image = new HavokImage(File.ReadAllBytes(files[attached.Value].Source));
                    names = image.Objects("hkbClipGenerator").Select(clip => image.Text(clip + BehaviorPatch.ClipFile)).OfType<string>().ToList();
                    BehaviorPatch.Single(image, "hkbBehaviorGraph");
                }
                catch (InvalidDataException e)
                {
                    Miss(mod, null, $"{attached.Value}: {e.Message}");
                    continue;
                }

                foreach (var owner in owners)
                {
                    To(_names, owner.File).AddRange(names);
                }

                foreach (var behavior in owners.Select(owner => owner.Behavior).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    To(_links, behavior).Add($"{folder}\\{Path.GetFileName(attached.Value)}");
                    To(_variables, behavior).AddRange(list.Variables);
                    linked = true;
                }
            }

            if (!linked && list.Simple > 0)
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

        public IEnumerable<(string File, byte[] Content)> Finish(List<Clip> clips)
        {
            var changed = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            // Klappt eine Änderung nicht, bleibt die Datei, wie sie davor war. Eine unpassende Mod hält so nicht alle anderen auf.
            void Change(string file, string mod, string? part, Action<HavokImage> change)
            {
                try
                {
                    var image = new HavokImage(changed.GetValueOrDefault(file) ?? Read(file) ?? throw Lost(file));
                    change(image);
                    changed[file] = image.Write();
                }
                catch (InvalidDataException e)
                {
                    Miss(mod, part, $"{file}: {e.Message}");
                }
            }

            foreach (var (mod, list) in _moves)
            {
                if (list.Furniture.Count > 0)
                {
                    Change(BehaviorPatch.Moves, mod, "Möbel", image => FnisPatch.AddFurniture(image, mod, list.Furniture));
                }

                if (list.Arms.Count > 0)
                {
                    Change(BehaviorPatch.Moves, mod, "Armhaltungen", image => FnisPatch.AddArms(image, mod, list.Arms));
                }

                foreach (var character in CharactersOf(BehaviorPatch.Folder.TrimEnd('/')))
                {
                    To(_names, character.File).AddRange(list.Furniture.SelectMany(sequence => sequence.Moves).Concat(list.Arms).Select(move => move.File));
                }
            }

            foreach (var (file, links) in _links)
            {
                Change(file, Path.GetFileNameWithoutExtension(file), null, image => FnisPatch.Link(image, links));
            }

            foreach (var (file, variables) in _variables.Where(entry => entry.Value.Count > 0))
            {
                Change(file, Path.GetFileNameWithoutExtension(file), "Variablen", image => FnisPatch.AddVariables(image, variables));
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
                            result.Add(new Character(file, $"{actor}/{behavior.Replace('\\', '/')}"));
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
