using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>Eine Mod im aktiven Profil.</summary>
public sealed record ModEntry(Mod Mod, bool Enabled);

/// <summary>Verbindet Mod-Ablage, Profil und Spielordner. Weiter unten stehende Mods gewinnen bei gleichen Dateien.</summary>
public sealed class ModManager
{
    internal const string ListName = "mods.json";
    internal const string BodyName = "body.json";
    internal const string OrderName = "order.json";
    internal const string SettingsName = "settings.json";
    private const string PlayName = "play.json";

    private readonly ProfileStore _profiles;
    private readonly ModLibrary _library;
    private readonly ModDeployer _deployer;
    private readonly AnimationBuilder? _animations;
    private readonly BodyBuilder? _bodies;
    private readonly BehaviorBuilder? _behaviors;
    private readonly string? _prefsFile;
    private readonly string? _savesRoot;
    private readonly ScriptRuntime? _runtime;

    private readonly Lock _deploying = new();
    private readonly ConcurrentDictionary<string, IReadOnlyList<SksePlugin>> _sksePlugins = new();

    private sealed record PlayState(List<PlayedMod>? LastStart, List<PlayedMod>? LastGood, PlayReport? Report);

    private sealed record Item(string Id, bool Enabled);

    // Plugins: die zuletzt eingetragenen. Nur sie darf NordCore wieder aus Plugins.txt entfernen.
    private sealed record ModList(List<Item> Mods, List<string> Plugins);

    public ModManager(
        ProfileStore profiles, ModLibrary library,
        ModDeployer deployer, Version? gameVersion = null, AnimationBuilder? animations = null, BodyBuilder? bodies = null,
        string? prefsFile = null, LoadOrderRuleStore? rules = null, string? savesRoot = null, ScriptRuntime? runtime = null, string? generated = null)
    {
        _runtime = runtime;
        _savesRoot = savesRoot;
        Rules = rules;
        _prefsFile = prefsFile;
        _bodies = bodies;
        _animations = animations;
        GameVersion = gameVersion;
        _profiles = profiles;
        _library = library;
        _library.GameData = deployer.DataFolder;
        _deployer = deployer;
        _behaviors = generated is null ? null : new BehaviorBuilder(generated, deployer.DataFolder);
    }

    public static ModManager Open(GameInstallation game, ProfileStore profiles)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NordCore");
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(game.Folder.TrimEnd('\\').ToLowerInvariant())))[..16];
        var settings = GraphicsSettings.SettingsFolder(game.Store);
        return new ModManager(
            profiles,
            new ModLibrary(Path.Combine(root, "mods")),
            new ModDeployer(game.Folder, Path.Combine(root, "deployed", key + ".json"), Path.Combine(root, "replaced")),
            game.Version,
            new AnimationBuilder(Path.Combine(root, "generated", key), new PandoraTool(Path.Combine(root, "tools", "pandora"))),
            new BodyBuilder(Path.Combine(root, "generated", key + "-body"), new BodySlideTool(Path.Combine(root, "tools", "bodyslide"))),
            Path.Combine(settings, "SkyrimPrefs.ini"),
            new LoadOrderRuleStore(Path.Combine(root, "rules")),
            Path.Combine(root, "saves"),
            ScriptRuntime.Shipped,
            Path.Combine(root, "generated", key + "-behaviors"));
    }

    public IAnimationTool? AnimationTool => _animations?.Tool;

    /// <summary>Das Werkzeug für Animationen, falls es noch fehlt und eine aktive Mod es braucht.</summary>
    public IAnimationTool? MissingAnimationTool => NeedsAnimations && _animations is { Tool.IsInstalled: false } builder ? builder.Tool : null;

    /// <summary>Vor dem nächsten Start müssen Animationen neu gebaut werden.</summary>
    public bool AnimationsOutdated =>
        NeedsAnimations && _animations is { } builder && builder.Find(_profiles.Active.Id, FilesOf(Mods)) is null;

    /// <summary>Mods, deren Animationen NordCore nicht oder nur teilweise einbauen konnte.</summary>
    public IReadOnlyList<string> FailedAnimations =>
        Mods.Any(entry => entry.Enabled && entry.Mod.HasAnimations) && _behaviors is { } builder ? builder.Missing ?? Rebuilt(builder) : [];

    private IReadOnlyList<string> Rebuilt(BehaviorBuilder builder)
    {
        lock (_deploying)
        {
            WantedFiles(Mods);
            return builder.Missing ?? [];
        }
    }

    /// <summary>Eine aktive Mod bringt Körperformen für BodySlide mit.</summary>
    public bool HasBodies => _bodies is not null && Mods.Any(entry => entry.Enabled && BodyCatalog.HasPresets(entry.Mod.Files));

    /// <summary>Eine aktive Mod enthält Vorlagen, für die BodySlide gebraucht wird.</summary>
    public bool NeedsBodies => _bodies is not null && Mods.Any(entry => entry.Enabled && entry.Mod.HasBodyTemplates);

    public IBodyTool? BodyTool => _bodies?.Tool;

    /// <summary>Die im Profil gewählte Körperform, solange eine aktive Mod welche mitbringt.</summary>
    public BodyChoice? Body => HasBodies
        && JsonFile.Read<BodyChoice>(BodyFile) is { Preset: not null, Variants: not null } choice ? choice : null;

    public bool BodyOutdated => Body is { } choice && _bodies!.Find(_profiles.Active.Id, choice, FilesOf(Mods)) is null;

    /// <summary>Vorlagen, die BodySlide nicht bauen konnte.</summary>
    public IReadOnlyList<string> FailedBodies =>
        Body is { } choice ? _bodies!.MissingIn(_profiles.Active.Id, choice, FilesOf(Mods)) : [];

    private string BodyFile => Path.Combine(_profiles.ProfileFolder(_profiles.Active), BodyName);

    public BodyCatalog ReadBodies() => BodyCatalog.Read(FilesOf(Mods));

    /// <summary>Merkt sich die Körperform. Gebaut wird sie vor dem nächsten Start. Mit null gelten wieder die Dateien der Mods.</summary>
    public void SetBody(BodyChoice? choice)
    {
        if (choice is null)
        {
            File.Delete(BodyFile);
        }
        else
        {
            JsonFile.Write(BodyFile, choice);
        }

        Log.Write($"Körperform: {choice?.Preset ?? "keine"}, Profil {_profiles.Active.Name}");
        Deploy(Mods);
    }

    // Je Mod nur, was vom Standardwert abweicht. So gelten neue Standardwerte einer Mod auch nach einem Update.
    private string SettingsFile => Path.Combine(_profiles.ProfileFolder(_profiles.Active), SettingsName);

    private Dictionary<string, Dictionary<string, JsonElement>> ReadSettings() =>
        JsonFile.Read<Dictionary<string, Dictionary<string, JsonElement>>>(SettingsFile) ?? [];

    /// <summary>Was sich an dieser Mod einstellen lässt.</summary>
    public IReadOnlyList<ModSetting> SettingsOf(Mod mod)
    {
        if (!SkMod.HasScripts(mod.Files) || SkMod.ManifestOf(mod) is not { } manifest)
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(Encoding.UTF8.GetString(File.ReadAllBytes(_library.FileOf(mod, manifest))).TrimStart('\uFEFF'));
            return ModSettings.Read(document.RootElement);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            Log.Write($"Einstellungen nicht lesbar: {mod.Name}: {e.Message}");
            return [];
        }
    }

    /// <summary>Die Werte, die im aktiven Profil gelten.</summary>
    public IReadOnlyDictionary<string, object> SettingValuesOf(Mod mod)
    {
        var changed = ReadSettings().GetValueOrDefault(mod.Package?.Id ?? "");
        return SettingsOf(mod).ToDictionary(setting => setting.Id, setting =>
            changed is not null && changed.TryGetValue(setting.Id, out var value) && setting.Accept(ModSettings.ValueOf(value)) is { } accepted ? accepted : setting.Default);
    }

    /// <summary>Merkt sich die Werte für das aktive Profil. Fehlende und unpassende gelten als Standardwert.</summary>
    public void SetSettings(Mod mod, IReadOnlyDictionary<string, object> values)
    {
        if (mod.Package is not { } package)
        {
            return;
        }

        var before = ReadSettings();
        var after = new Dictionary<string, Dictionary<string, JsonElement>>(before);
        after.Remove(package.Id);
        var changed = SettingsOf(mod).Where(setting => values.TryGetValue(setting.Id, out var value) && setting.Accept(value) is { } accepted && !accepted.Equals(setting.Default))
            .ToDictionary(setting => setting.Id, setting => JsonSerializer.SerializeToElement(setting.Accept(values[setting.Id])));
        if (changed.Count > 0)
        {
            after[package.Id] = changed;
        }

        try
        {
            WriteSettings(after);
            Deploy(Mods);
        }
        catch
        {
            WriteSettings(before);
            Deploy(Mods);
            throw;
        }

        Log.Write($"Einstellungen geändert: {mod.Name}, {changed.Count} eigene Werte, Profil {_profiles.Active.Name}");
    }

    private void WriteSettings(Dictionary<string, Dictionary<string, JsonElement>> settings)
    {
        if (settings.Count == 0)
        {
            File.Delete(SettingsFile);
        }
        else
        {
            JsonFile.Write(SettingsFile, settings);
        }
    }

    private bool NeedsAnimations => Mods.Any(entry => entry.Enabled && entry.Mod.NeedsPandora);

    public Mod? ActiveEnb => Mods.LastOrDefault(entry => entry.Enabled && entry.Mod.IsEnb)?.Mod;

    public bool HasEnbPreset => Mods.Any(entry => entry.Enabled && entry.Mod.IsEnbPreset);

    /// <summary>ENB rechnet mit dem großen Farbumfang, sonst stimmen die Farben nicht.</summary>
    public bool EnbNeedsRenderTargets => _prefsFile is not null && File.Exists(_prefsFile)
        && !IniFile.SameValue(IniFile.Load(_prefsFile).Get(new("Display", "bUse64bitsHDRRenderTarget")), "1");

    public Version? GameVersion { get; }

    public LoadOrderRuleStore? Rules { get; }

    /// <summary>Die Ladereihenfolge, wie sie zuletzt eingesetzt wurde. Vor dem ersten Abgleich ist sie leer.</summary>
    public LoadOrder Order { get; private set; } = new([], [], false);

    /// <summary>Das im Profil aktive SKSE, das auch zur Spielversion passt.</summary>
    public Mod? ActiveSkse => Mods.LastOrDefault(entry => entry.Enabled && IsFittingSkse(entry.Mod))?.Mod;

    /// <summary>Ein schon importiertes SKSE, das zur Spielversion passt.</summary>
    public Mod? FittingSkse => _library.Mods.LastOrDefault(IsFittingSkse);

    /// <summary>Eine schon importierte Address Library, die zur Spielversion passt.</summary>
    public Mod? FittingAddressLibrary => _library.Mods.LastOrDefault(mod => mod.IsAddressLibrary && AddressLibrary.Fits(mod.Files, GameVersion));

    /// <summary>Die Address Library für diese Spielversion ist aktiv, einerlei woher sie stammt.</summary>
    public bool HasAddressLibrary => GameVersion is null || AddressLibrary.FileFor(GameVersion) is var file
        && (Mods.Any(entry => entry.Enabled && entry.Mod.Files.Contains(file, StringComparer.OrdinalIgnoreCase)) || _deployer.HasForeign(file));

    /// <summary>Aktive Mods, die ohne die noch fehlende Address Library nicht laufen.</summary>
    public IReadOnlyList<Mod> MissingAddressLibrary => HasAddressLibrary ? []
        : Mods.Where(entry => entry.Enabled && SksePluginsOf(entry.Mod).Any(plugin => plugin.NeedsAddressLibrary && plugin.Fits(GameVersion!))).Select(entry => entry.Mod).ToList();

    /// <summary>SKSE-Erweiterungen dieser Mod, die SKSE in dieser Spielversion nicht lädt. NordCore setzt sie nicht ein.</summary>
    public IReadOnlyList<string> UnfittingPluginsOf(Mod mod) => GameVersion is not { } game ? []
        : SksePluginsOf(mod).Where(plugin => !plugin.Fits(game)).Select(plugin => plugin.Name).ToList();

    /// <summary>Dasselbe vor dem Import. Null, wenn das Nachsehen bei einem großen Archiv zu lange dauert.</summary>
    public IReadOnlyList<string>? UnfittingPluginsIn(ModArchive archive, ModAnalysis analysis, CancellationToken cancel = default)
    {
        var files = analysis.Files.Where(file => IsSksePlugin(file.Target)).ToList();
        if (files.Count == 0 || GameVersion is null)
        {
            return [];
        }

        if (!archive.IsQuickToRead)
        {
            return null;
        }

        var folder = Directory.CreateTempSubdirectory("nordcore-").FullName;
        try
        {
            archive.Extract(files.ToDictionary(file => file.Source, file => file.Target, StringComparer.OrdinalIgnoreCase), folder, cancel: cancel);
            return Unfitting(files.Select(file => Path.Combine(folder, SafePath.Normalize(file.Target))));
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Ein Virenscanner kann die Dateien noch festhalten.
                Log.Write($"Zwischenablage nicht gelöscht: {folder}: {e.Message}");
            }
        }
    }

    /// <summary>Dasselbe für die Auswahl aus einem schon entpackten Archiv.</summary>
    public IReadOnlyList<string> UnfittingPluginsIn(UnpackedMod unpacked, ModAnalysis resolved) =>
        Unfitting(resolved.Files.Where(file => IsSksePlugin(file.Target)).Select(file => Path.Combine(unpacked.Folder, SafePath.Normalize(file.Source))));

    private List<string> Unfitting(IEnumerable<string> files) => GameVersion is not { } game ? []
        : files.Select(SksePlugin.Read).OfType<SksePlugin>().Where(plugin => !plugin.Fits(game)).Select(plugin => plugin.Name).ToList();

    /// <summary>Erklärt, warum diese Erweiterungen im Spiel fehlen.</summary>
    public string UnfittingHint(IReadOnlyList<string> plugins) =>
        $"NordCore lässt {string.Join(", ", plugins)} im Spiel weg, weil diese Ausgabe der Mod nicht für Skyrim {GameVersion?.ToString(3)} gemacht ist. "
        + "Die Mod funktioniert so nicht oder nur teilweise. Suche auf ihrer Seite nach einer passenden Ausgabe.";

    /// <summary>Aktive Mods, von denen NordCore Erweiterungen weglässt.</summary>
    public IReadOnlyList<Mod> ModsWithUnfittingPlugins => Mods.Where(entry => entry.Enabled && UnfittingPluginsOf(entry.Mod).Count > 0).Select(entry => entry.Mod).ToList();

    /// <summary>Ob NordCore in dieser Spielversion Skripte aus .skmod-Mods ausführen kann.</summary>
    public bool CanRunScripts => _runtime?.Fits(GameVersion) == true;

    // SKSE sucht nur direkt in diesem Ordner.
    private static bool IsSksePlugin(string target) => target.Count(c => c == '/') == 2 && Skse.IsNeededBy([target]);

    // Die Dateien einer Mod ändern sich nicht, einmal lesen genügt.
    private IReadOnlyList<SksePlugin> SksePluginsOf(Mod mod) => _sksePlugins.GetOrAdd(mod.DeployId, _ => mod.Files
        .Where(IsSksePlugin)
        .Select(file => SksePlugin.Read(_library.FileOf(mod, file))).OfType<SksePlugin>().ToList());

    /// <summary>Alle Mods in der Reihenfolge des aktiven Profils. Dort noch unbekannte stehen am Ende.</summary>
    public IReadOnlyList<ModEntry> Mods
    {
        get
        {
            // Wird für jede Anzeige sehr oft gebraucht, die Dateien ändern sich dabei nicht.
            var state = (_profiles.Active.Id, _library.Changes, _writes);
            if (_known is not { } known || known.State != state)
            {
                _known = known = new(state, EntriesOf(_profiles.Active));
            }

            return known.Entries;
        }
    }

    /// <summary>Wie viele Dateien gerade im Spiel eingesetzt oder entfernt sind. Null, wenn nichts läuft.</summary>
    public (int Done, int Total)? DeployProgress => _deployer.Progress;

    private sealed record Known((string, int, int) State, IReadOnlyList<ModEntry> Entries);

    private Known? _known;
    private int _writes;

    public Mod Import(ModArchive archive, ModAnalysis analysis, IProgress<ImportProgress>? progress = null, CancellationToken cancel = default)
    {
        // Vorher festhalten, damit die neue Mod sicher am Ende steht.
        var entries = Mods;
        return Register(_library.Import(archive, analysis, progress, cancel), entries);
    }

    /// <summary>Entpackt eine Mod mit Auswahl-Installer. Danach folgen OpenInstaller und Import.</summary>
    /// <param name="replaced">Die Mod, die neu installiert wird.</param>
    public UnpackedMod Unpack(
        ModArchive archive, IProgress<ImportProgress>? progress = null, CancellationToken cancel = default, Mod? replaced = null) =>
        _library.Unpack(archive, progress, cancel, replaced);

    /// <summary>Bei einer Neuinstallation ist die bisherige Auswahl vorgegeben.</summary>
    /// <param name="choices">Eine andere Vorgabe, etwa aus einer geteilten Mod-Liste.</param>
    public FomodInstaller OpenInstaller(UnpackedMod unpacked, Mod? replaced = null, IReadOnlyList<string>? choices = null)
    {
        var installer = FomodInstaller.Load(unpacked.Folder, file => StateOf(file, replaced?.Id), GameVersion);
        installer.Preselect(replaced?.Choices ?? choices ?? []);
        return installer;
    }

    public Mod Import(UnpackedMod unpacked, ModAnalysis resolved, IProgress<ImportProgress>? progress = null, CancellationToken cancel = default)
    {
        var entries = Mods;
        return Register(_library.Import(unpacked, resolved, progress: progress, cancel: cancel), entries);
    }

    /// <summary>
    /// Ersetzt eine Mod durch eine frisch entpackte. Platz und Schalter bleiben in allen Profilen erhalten.
    /// Schlägt etwas fehl, gilt wieder der bisherige Stand.
    /// </summary>
    public Mod Reinstall(Mod mod, ModArchive archive, ModAnalysis analysis, IProgress<ImportProgress>? progress = null, CancellationToken cancel = default) =>
        Reinstall(mod, analysis, apply => _library.Import(archive, analysis, progress, cancel, mod, apply));

    public Mod Reinstall(
        Mod mod, UnpackedMod unpacked, ModAnalysis resolved, IProgress<ImportProgress>? progress = null, CancellationToken cancel = default) =>
        Reinstall(mod, resolved, apply => _library.Import(unpacked, resolved, mod, apply, progress, cancel));

    private Mod Reinstall(Mod mod, ModAnalysis analysis, Func<Action, Mod> replace)
    {
        var targets = analysis.Files.Select(file => file.Target).ToList();
        if (mod.IsSkse != Skse.IsSkse(targets) || mod.IsEnb != Enb.IsEnb(targets) || mod.IsAddressLibrary != AddressLibrary.IsAddressLibrary(targets))
        {
            throw new InvalidDataException($"Dieses Archiv gehört nicht zu „{mod.Name}“.");
        }

        var before = Problems(Mods).ToList();
        var applied = false;
        try
        {
            var result = replace(() =>
            {
                ThrowIfAny(Problems(Mods).Except(before));

                applied = true;
                Deploy(Mods);
            });
            Log.Write($"Mod neu installiert: {result.Name} ({result.Files.Count} Dateien)");
            return result;
        }
        catch when (applied)
        {
            Log.Write("Neuinstallation fehlgeschlagen, bisheriger Stand wird wiederhergestellt.");
            Deploy(Mods);
            throw;
        }
    }

    private FomodFileState StateOf(string file, string? ignored)
    {
        if (file.StartsWith("data/", StringComparison.OrdinalIgnoreCase))
        {
            file = file["data/".Length..];
        }

        bool Contains(Mod mod) => mod.Id != ignored && mod.Files.Contains(file, StringComparer.OrdinalIgnoreCase);
        return Mods.Any(entry => entry.Enabled && Contains(entry.Mod)) || _deployer.HasForeign(file) ? FomodFileState.Active
            : _library.Mods.Any(Contains) ? FomodFileState.Inactive
            : FomodFileState.Missing;
    }

    private Mod Register(Mod mod, IReadOnlyList<ModEntry> entries)
    {
        // SKSE steht vorn, damit Mods seine Skripte ersetzen können und nicht umgekehrt.
        // Dasselbe gilt für ENB und seine Presets und für den Grundkörper und seine Aufsätze.
        var first = mod.IsTool ? 0
            : mod.IsBodyBase ? entries.ToList().FindIndex(entry => entry.Mod.HasBodyTemplates && !entry.Mod.IsBodyBase)
            : -1;
        var list = entries.ToList();
        list.Insert(first < 0 ? list.Count : first, new ModEntry(mod, false));
        Save(list);
        Log.Write($"Mod importiert: {mod.Name} ({mod.Files.Count} Dateien)");
        return mod;
    }

    /// <summary>Schaltet eine Mod im aktiven Profil um. Schlägt es fehl, gilt wieder der bisherige Stand.</summary>
    /// <returns>Was dafür mit eingeschaltet wurde, weil die Mod es braucht.</returns>
    public IReadOnlyList<Mod> SetEnabled(Mod mod, bool enabled)
    {
        var needed = enabled ? NeededBy(mod) : [];
        // Jedes Werkzeug kann es nur einmal geben, ein neues löst das alte ab.
        Change(Mods.Select(entry =>
            entry.Mod.Id == mod.Id ? entry with { Enabled = enabled }
            : needed.Contains(entry.Mod) ? entry with { Enabled = true }
            : enabled && ((mod.IsSkse && entry.Mod.IsSkse) || (mod.IsEnb && entry.Mod.IsEnb) || (mod.IsAddressLibrary && entry.Mod.IsAddressLibrary)) ? entry with { Enabled = false }
            : entry).ToList());
        Log.Write($"Mod {(enabled ? "aktiviert" : "deaktiviert")}: {mod.Name}, Profil {_profiles.Active.Name}{(needed.Count == 0 ? "" : $", dafür auch {string.Join(", ", needed.Select(other => other.Name))}")}");
        return needed;
    }

    // Importierte, aber ausgeschaltete Mods, ohne die diese nicht läuft, auch über mehrere Stufen. Was gar nicht da ist, meldet danach die Prüfung.
    private List<Mod> NeededBy(Mod mod)
    {
        var off = Mods.Where(entry => !entry.Enabled && entry.Mod.Id != mod.Id).Select(entry => entry.Mod).ToList();
        var active = Mods.Where(entry => entry.Enabled).Select(entry => entry.Mod).Append(mod).ToList();
        var available = _deployer.ForeignPlugins().Concat(active.SelectMany(NamesOf)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var skse = active.Any(other => other.IsSkse);
        var result = new List<Mod>();
        var open = new Queue<Mod>([mod]);

        void Add(Mod other)
        {
            result.Add(other);
            off.Remove(other);
            available.UnionWith(NamesOf(other));
            skse |= other.IsSkse;
            open.Enqueue(other);
        }

        while (open.TryDequeue(out var current))
        {
            foreach (var need in current.Plugins.SelectMany(plugin => plugin.Masters).Concat(current.Package?.Needs ?? []))
            {
                if (!available.Contains(need) && off.FindLast(other => NamesOf(other).Contains(need, StringComparer.OrdinalIgnoreCase)) is { } other)
                {
                    Add(other);
                }
            }

            if (current.NeedsSkse && !skse && off.FindLast(other => other.IsSkse && IsFittingSkse(other)) is { } loader)
            {
                Add(loader);
            }
        }

        return result;

        static IEnumerable<string> NamesOf(Mod mod) => mod.Plugins.Select(plugin => plugin.Name).Concat(mod.Package is { } package ? [package.Id] : []);
    }

    /// <summary>Verschiebt eine Mod um eine Stelle: -1 nach oben, 1 nach unten.</summary>
    public void Move(Mod mod, int step)
    {
        var entries = Mods.ToList();
        var index = entries.FindIndex(entry => entry.Mod.Id == mod.Id);
        var target = index + step;
        // Werkzeuge stehen nicht in der sichtbaren Liste, sonst schiene nichts zu passieren.
        while (target >= 0 && target < entries.Count && entries[target].Mod.IsTool)
        {
            target += step;
        }

        if (target >= 0 && target < entries.Count)
        {
            var entry = entries[index];
            entries.RemoveAt(index);
            entries.Insert(target, entry);
            Change(entries);
        }
    }

    /// <summary>Nimmt die Mod aus dem Spiel und löscht sie aus der Ablage.</summary>
    public void Remove(Mod mod)
    {
        Change(Mods.Where(entry => entry.Mod.Id != mod.Id).ToList());
        _library.Remove(mod);
        Log.Write($"Mod entfernt: {mod.Name}");
    }

    /// <summary>Andere Profile, in denen die Mod aktiv ist.</summary>
    public IReadOnlyList<string> OtherProfilesUsing(Mod mod) => _profiles.Profiles
        .Where(profile => profile.Id != _profiles.Active.Id
            && EntriesOf(profile).Any(entry => entry.Enabled && entry.Mod.Id == mod.Id))
        .Select(profile => profile.Name).ToList();

    /// <summary>Aktive Mods, die sich mit dieser um dieselben Dateien streiten, mit Anzahl. Wins: diese Mod gewinnt.</summary>
    public IReadOnlyList<(Mod Other, int Files, bool Wins)> ConflictsOf(Mod mod)
    {
        var entries = Mods.ToList();
        var own = entries.FindIndex(entry => entry.Mod.Id == mod.Id);
        var files = mod.Files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return entries.Select((entry, index) => (entry, index))
            .Where(item => item.index != own && item.entry.Enabled)
            .Select(item => (item.entry.Mod, item.entry.Mod.Files.Count(files.Contains), item.index < own))
            .Where(conflict => conflict.Item2 > 0).ToList();
    }

    /// <summary>Stellt den Spielordner auf das aktive Profil ein, etwa nach einem Profilwechsel oder vor dem Start.</summary>
    /// <exception cref="InvalidDataException">Eine Mod passt nicht, die Meldung nennt den Grund.</exception>
    /// <param name="build">Baut vorher Körper und Animationen neu, falls sich daran etwas geändert hat. Das dauert einige Sekunden.</param>
    public void Sync(bool build = false)
    {
        var entries = Mods;
        ThrowIfAny(Problems(entries));

        if (build && BodyOutdated)
        {
            _bodies!.Build(_profiles.Active.Id, Body!, FilesOf(entries));
        }

        if (build && AnimationsOutdated)
        {
            _animations!.Build(_profiles.Active.Id, FilesOf(entries));
        }

        Deploy(entries);
    }

    private void Change(List<ModEntry> entries)
    {
        var previous = Mods;
        // Ein schon vorher bestehender Mangel darf das Abschalten anderer Mods nicht verhindern.
        ThrowIfAny(Problems(entries).Except(Problems(previous)));

        try
        {
            Save(entries);
            Deploy(entries);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write($"Mod-Änderung fehlgeschlagen, bisheriger Stand wird wiederhergestellt: {e}");
            Save(previous);
            Deploy(previous);
            throw;
        }
    }

    /// <summary>Berechnet Reihenfolge und Hinweise neu, ohne etwas am Spiel zu ändern.</summary>
    public void RefreshOrder()
    {
        lock (_deploying)
        {
            var files = WantedFiles(Mods);
            Order = CreateOrder(PluginsIn(Mods, files), Read(_profiles.Active).Plugins, name => files[name].Source);
        }
    }

    private void Deploy(IReadOnlyList<ModEntry> entries)
    {
        lock (_deploying)
        {
            var files = WantedFiles(entries);
            _deployer.Sync(files.Values);
            var list = Read(_profiles.Active);
            Order = CreateOrder(PluginsIn(entries, files), list.Plugins, name => files[name].Source);
            var sorted = Order.Plugins.ToList();
            // Erst die Vereinigung merken: Bricht das Schreiben ab, bleibt bekannt, welche Zeilen von NordCore sind.
            Write(list with { Plugins = list.Plugins.Union(sorted, StringComparer.OrdinalIgnoreCase).ToList() });
            PluginList.Update(_profiles.PluginsFile, list.Plugins, sorted);
            Write(list with { Plugins = sorted });
        }
    }

    // Bei gleichnamigen Plugins gilt das der letzten Mod, denn nur dieses liegt im Spielordner.
    private static List<ModPlugin> PluginsIn(IReadOnlyList<ModEntry> entries, Dictionary<string, DeployFile> files) => entries
        .Where(entry => entry.Enabled).SelectMany(entry => entry.Mod.Plugins.Where(plugin => files[plugin.Name].ModId == entry.Mod.DeployId)).ToList();

    private Dictionary<string, DeployFile> WantedFiles(IReadOnlyList<ModEntry> entries)
    {
        var files = FilesOf(entries).ToDictionary(file => file.Target, StringComparer.OrdinalIgnoreCase);
        var own = files.Values.ToList();
        var body = Body is { } choice ? _bodies!.Find(_profiles.Active.Id, choice, own) : null;
        var animations = NeedsAnimations ? _animations?.Find(_profiles.Active.Id, own) : null;
        // Erzeugte Dateien entstehen aus denen der Mods und gelten deshalb immer.
        foreach (var file in (body ?? []).Concat(animations ?? []))
        {
            files[file.Target] = file;
        }

        var plugins = LoadedForeign(Read(_profiles.Active).Plugins).Concat(PluginsIn(entries, files).Select(plugin => plugin.Name));
        foreach (var file in _behaviors?.Build(_profiles.Active.Id, files, plugins) ?? [])
        {
            files[file.Target] = file;
        }

        if (CanRunScripts && SkMod.HasScripts(files.Keys))
        {
            var runtime = _runtime!.ToDeploy();
            files[runtime.Target] = runtime;
            if (File.Exists(SettingsFile))
            {
                // Der Hash gehört zur Kennung, damit geänderte Werte die alten im Spielordner ersetzen.
                var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(SettingsFile)))[..12].ToLowerInvariant();
                files[SkMod.SettingsTarget] = new DeployFile(SkMod.SettingsTarget, $"nordcore-settings-{hash}", SettingsFile);
            }
        }

        return files;
    }

    // Skyrim und die Creations lädt das Spiel von sich aus, andere fremde Plugins nur, wenn sie eingeschaltet sind.
    private IEnumerable<string> LoadedForeign(List<string> previous)
    {
        var creations = Path.Combine(Path.GetDirectoryName(_deployer.DataFolder)!, "Skyrim.ccc");
        var loaded = PluginList.ReadEnabled(_profiles.PluginsFile).Except(previous, StringComparer.OrdinalIgnoreCase)
            .Concat(["Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm"])
            .Concat(File.Exists(creations) ? File.ReadAllLines(creations).Select(line => line.Trim()) : []);
        return _deployer.ForeignPlugins().Intersect(loaded, StringComparer.OrdinalIgnoreCase);
    }

    private LoadOrder CreateOrder(List<ModPlugin> plugins, List<string> previous, Func<string, string> fileOf)
    {
        var active = LoadedForeign(previous).Concat(plugins.Select(plugin => plugin.Name));
        try
        {
            return LoadOrder.Create(plugins, Rules?.Load(), new RuleContext(_deployer.DataFolder, active), fileOf, OwnRules);
        }
        catch (RegexMatchTimeoutException e)
        {
            Log.Write($"Regeln für die Ladereihenfolge übergangen: {e.Message}");
            return new LoadOrder(PluginList.Sort(plugins), [], false);
        }
    }

    // Je Datei nur die der weiter unten stehenden Mod, geordnet nach der Reihenfolge der Mods.
    // Unpassende SKSE-Erweiterungen fehlen: SKSE lädt sie ohnehin nicht und hält den Start mit einer Meldung an.
    private List<DeployFile> FilesOf(IEnumerable<ModEntry> entries)
    {
        var files = new Dictionary<string, (int Place, DeployFile File)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (place, mod) in entries.Where(entry => entry.Enabled).Select(entry => entry.Mod).Index())
        {
            var unfitting = UnfittingPluginsOf(mod);
            foreach (var file in mod.Files)
            {
                if (unfitting.Count > 0 && IsSksePlugin(file) && unfitting.Contains(Path.GetFileName(file)))
                {
                    continue;
                }

                files[file] = (place, new DeployFile(file, mod.DeployId, _library.FileOf(mod, file)));
            }
        }

        return files.Values.OrderBy(item => item.Place).Select(item => item.File).ToList();
    }

    private bool IsFittingSkse(Mod mod) => mod.IsSkse && Skse.Fits(mod.Files, GameVersion);

    // Gleich alles nennen, damit man nicht nach jeder Korrektur auf die nächste Lücke stößt.
    private static void ThrowIfAny(IEnumerable<string> problems)
    {
        var all = problems.ToList();
        if (all.Count > 0)
        {
            throw new InvalidDataException(string.Join("\n", all.Take(5)) + (all.Count > 5 ? $"\nund {all.Count - 5} weitere" : ""));
        }
    }

    private IEnumerable<string> Problems(IReadOnlyList<ModEntry> entries) => entries
        .Where(entry => entry.Enabled && entry.Mod.IsSkse && !IsFittingSkse(entry.Mod))
        .Select(entry => $"SKSE {entry.Mod.Version} passt nicht zu Skyrim {GameVersion!.ToString(3)}. Richte unter „Werkzeuge“ die passende Version ein oder schalte SKSE aus.")
        .Concat(MissingMasters(entries));

    private IEnumerable<string> MissingMasters(IReadOnlyList<ModEntry> entries)
    {
        var active = entries.Where(entry => entry.Enabled).Select(entry => entry.Mod).ToList();
        var available = _deployer.ForeignPlugins()
            .Concat(active.SelectMany(mod => mod.Plugins).Select(plugin => plugin.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (from mod in active
               from plugin in mod.Plugins
               from master in plugin.Masters
               where !available.Contains(master)
               select $"„{mod.Name}“ braucht {master}, das nicht aktiv ist.").Distinct();
    }

    /// <summary>Kennungen der aktiven Mods, die so nicht richtig laufen. Für alle auf einmal, damit auch lange Listen schnell bleiben.</summary>
    public IReadOnlySet<string> ModsWithProblems()
    {
        var active = Mods.Where(entry => entry.Enabled).Select(entry => entry.Mod).ToList();
        var available = _deployer.ForeignPlugins().Concat(active.SelectMany(mod => mod.Plugins).Select(plugin => plugin.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var faulty = Order.Notes.Where(note => note.IsError && note.Plugin is not null).Select(note => note.Plugin!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var library = MissingAddressLibrary.Select(mod => mod.Id).ToHashSet();
        var skse = ActiveSkse is not null;
        return active.Where(mod => library.Contains(mod.Id) || MissingPackagesFor(mod.Package).Count > 0 || (mod.NeedsSkse && !skse) || (SkMod.HasScripts(mod.Files) && !CanRunScripts) || UnfittingPluginsOf(mod).Count > 0
            || mod.Plugins.Any(plugin => faulty.Contains(plugin.Name) || plugin.Masters.Any(master => !available.Contains(master))))
            .Select(mod => mod.Id).ToHashSet();
    }

    /// <summary>Was dieser Mod fehlt, mit der schon importierten Mod oder der Seite, wo es das gibt.</summary>
    public IReadOnlyList<(MissingFile File, Mod? Imported)> MissingFor(Mod mod)
    {
        var entries = Mods;
        var available = _deployer.ForeignPlugins().Concat(entries.Where(entry => entry.Enabled).SelectMany(entry => entry.Mod.Plugins).Concat(mod.Plugins).Select(plugin => plugin.Name));
        var rules = Rules?.Load();
        return mod.Plugins.SelectMany(plugin => plugin.Masters).Concat(mod.Package?.Needs.Where(ModAnalysis.IsPlugin) ?? []).Except(available, StringComparer.OrdinalIgnoreCase)
            .Select(master => new MissingFile(master, master, rules?.For(master).Links.FirstOrDefault()))
            .Concat(Order.Notes.Where(note => mod.Plugins.Any(plugin => plugin.Name == note.Plugin)).Select(note => note.Missing).OfType<MissingFile>())
            .DistinctBy(file => file.File, StringComparer.OrdinalIgnoreCase)
            .Select(file => (file, entries.LastOrDefault(entry => !entry.Enabled && entry.Mod.Id != mod.Id && entry.Mod.Files.Contains(file.File, StringComparer.OrdinalIgnoreCase))?.Mod))
            .ToList();
    }

    /// <summary>Andere .skmod-Mods und Plugins, die eine Mod laut ihrer mod.json braucht und die nicht aktiv sind.</summary>
    public IReadOnlyList<string> MissingPackagesFor(SkModInfo? package)
    {
        if (package is null || package.Needs.Count == 0)
        {
            return [];
        }

        var active = Mods.Where(entry => entry.Enabled).Select(entry => entry.Mod).ToList();
        var available = active.Select(mod => mod.Package?.Id).OfType<string>().Concat(active.SelectMany(mod => mod.Plugins).Select(plugin => plugin.Name))
            .Concat(_deployer.ForeignPlugins()).Append(SkMod.SkseNeed).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return package.Needs.Where(need => !available.Contains(need)).ToList();
    }

    /// <summary>Die schon importierte Fassung derselben .skmod.</summary>
    public Mod? FindPackage(SkModInfo? package) => package is null ? null : _library.Mods.LastOrDefault(mod => mod.Package?.Id == package.Id);

    /// <summary>Speichert eine Mod als .skmod.</summary>
    public void CreatePackage(Mod mod, string target) => SkMod.Create(mod, file => _library.FileOf(mod, file), target);

    /// <summary>Das Bild einer .skmod oder null.</summary>
    public string? IconOf(Mod mod) => SkMod.IconOf(mod) is { } icon ? _library.FileOf(mod, icon) : null;

    /// <summary>Das aktive Profil zum Weitergeben. Nur Namen und Kennungen, keine Dateien und keine Pfade.</summary>
    public SharedList Export(Func<Mod, NexusSource?> sourceOf) => new(
        SharedList.CurrentFormat, _profiles.Active.Name, GameVersion?.ToString(3),
        Mods.Where(entry => entry.Enabled).Select(entry => entry.Mod).Select(mod => sourceOf(mod) is var source
            ? new SharedMod(mod.Name, mod.Version, mod.ArchiveName, mod.ArchiveHash, source?.ModId, source?.FileId, mod.Choices)
            : null!).ToList(),
        OwnRules.ToList(), Body);

    /// <summary>
    /// Legt aus einer geteilten Liste ein neues Profil an und wechselt dorthin. Mods, denen etwas fehlt, bleiben aus.
    /// </summary>
    /// <returns>Namen der Mods, die aus bleiben mussten.</returns>
    public IReadOnlyList<string> CreateProfile(string name, SharedList list, Func<Mod, NexusSource?> sourceOf)
    {
        var known = Mods.Select(entry => entry.Mod).ToList();
        var wanted = list.Mods.Select(shared => shared.FindIn(known, sourceOf)).OfType<Mod>().DistinctBy(mod => mod.Id).ToList();
        var entries = wanted.Select(mod => new ModEntry(mod, true)).Concat(known.ExceptBy(wanted.Select(mod => mod.Id), mod => mod.Id).Select(mod => new ModEntry(mod, false))).ToList();
        var off = new List<string>();
        // Fällt eine Mod weg, kann einer anderen ihr Master fehlen.
        while (entries.FindIndex(entry => entry.Enabled && Problems(entries).Except(Problems(entries.Where(other => other != entry).ToList())).Any()) is var index and >= 0)
        {
            off.Add(entries[index].Mod.Name);
            entries[index] = entries[index] with { Enabled = false };
        }

        var profile = _profiles.Create(name);
        // Die Plugins des kopierten Profils bleiben eingetragen, damit der Abgleich sie austragen kann.
        JsonFile.Write(ListFile(profile), Read(profile) with { Mods = entries.Select(entry => new Item(entry.Mod.Id, entry.Enabled)).ToList() });
        JsonFile.Write(Path.Combine(_profiles.ProfileFolder(profile), OrderName), list.Rules);
        File.Delete(Path.Combine(_profiles.ProfileFolder(profile), BodyName));
        File.Delete(Path.Combine(_profiles.ProfileFolder(profile), SettingsName));
        _profiles.Activate(profile);
        if (list.Body is { } body && ReadBodies().Presets.Any(preset => preset.Name == body.Preset))
        {
            JsonFile.Write(BodyFile, body);
        }

        Sync();
        Log.Write($"Profil aus Mod-Liste angelegt: {name}, {wanted.Count - off.Count} von {list.Mods.Count} Mods aktiv");
        return off;
    }

    /// <summary>Legt ein Profil an, in dem alle Mods aus sind. Werkzeuge wie SKSE bleiben an, denn sie ändern allein nichts am Spiel.</summary>
    public Profile CreateProfile(string name)
    {
        var entries = Mods;
        var profile = _profiles.Create(name);
        // Die Plugins des kopierten Profils bleiben eingetragen, damit der Abgleich sie austragen kann.
        JsonFile.Write(ListFile(profile), Read(profile) with { Mods = entries.Select(entry => new Item(entry.Mod.Id, entry.Enabled && entry.Mod.IsTool)).ToList() });
        File.Delete(Path.Combine(_profiles.ProfileFolder(profile), BodyName));
        File.Delete(Path.Combine(_profiles.ProfileFolder(profile), OrderName));
        File.Delete(Path.Combine(_profiles.ProfileFolder(profile), SettingsName));
        return profile;
    }

    public string ProfileName => _profiles.Active.Name;

    public string? CheckProfileName(string name) => _profiles.CheckName(name);

    /// <summary>Eigene Regeln des Profils für die Ladereihenfolge.</summary>
    public IReadOnlyList<OwnOrderRule> OwnRules =>
        (JsonFile.Read<List<OwnOrderRule>>(OrderFile) ?? []).Where(rule => rule is { Plugin: not null, After: not null }).ToList();

    private string OrderFile => Path.Combine(_profiles.ProfileFolder(_profiles.Active), OrderName);

    /// <exception cref="InvalidDataException">Die Regel lässt sich nicht einhalten. Dann wird sie nicht gemerkt.</exception>
    public void AddOwnRule(OwnOrderRule rule)
    {
        var before = OwnRules;
        JsonFile.Write(OrderFile, before.Append(rule).Distinct().ToList());
        try
        {
            Deploy(Mods);
            if (Order.Notes.Any(note => note.Plugin == rule.Plugin && note.Text == LoadOrder.RejectionOf(rule)))
            {
                throw new InvalidDataException(LoadOrder.RejectionOf(rule));
            }
        }
        catch
        {
            JsonFile.Write(OrderFile, before);
            Deploy(Mods);
            throw;
        }
    }

    public void RemoveOwnRule(OwnOrderRule rule)
    {
        JsonFile.Write(OrderFile, OwnRules.Where(known => known != rule).ToList());
        Deploy(Mods);
    }

    private string PlayFile => Path.Combine(_profiles.ProfileFolder(_profiles.Active), PlayName);

    // Der Bericht ist nur eine Hilfe. Ist er beschädigt, fängt er neu an.
    private PlayState Play
    {
        get
        {
            try
            {
                return JsonFile.Read<PlayState>(PlayFile) is { } state && state.Report is null or { Findings: not null } ? state : new PlayState(null, null, null);
            }
            catch (InvalidDataException e)
            {
                Log.Write(e.Message);
                return new PlayState(null, null, null);
            }
        }
    }

    /// <summary>Der Bericht zum letzten Spiel mit diesem Profil.</summary>
    public PlayReport? LastReport => Play.Report;

    private List<PlayedMod> ActiveMods => Mods.Where(entry => entry.Enabled).Select(entry => new PlayedMod(entry.Mod.DeployId, entry.Mod.Name)).ToList();

    /// <summary>Vor jedem Start. Haben sich die Mods geändert, werden vorher die Spielstände gesichert.</summary>
    /// <returns>Eine Warnung, wenn das Sichern nicht ging.</returns>
    public string? BeginPlay()
    {
        var state = Play;
        var active = ActiveMods;
        string? warning = null;
        try
        {
            if (!(state.LastStart ?? []).ToHashSet().SetEquals(active))
            {
                Saves?.Create(SaveFolder, "Mods geändert");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Spielstände nicht gesichert: {e}");
            warning = $"Deine Spielstände ließen sich vor dem Start nicht sichern: {e.Message}";
        }

        JsonFile.Write(PlayFile, state with { LastStart = active });
        return warning;
    }

    /// <summary>Wertet nach dem Spiel aus, was SKSE und Windows darüber festgehalten haben.</summary>
    /// <param name="skseFolder">Ordner mit den Protokollen von SKSE und seinen Erweiterungen.</param>
    public PlayReport EndPlay(DateTime startedUtc, DateTime endedUtc, string skseFolder)
    {
        var active = Mods.Where(entry => entry.Enabled).Select(entry => (entry.Mod, SksePluginsOf(entry.Mod))).ToList();
        var state = Play;
        var report = PlayReport.Create(
            startedUtc.ToLocalTime(), endedUtc.ToLocalTime(), active, ActiveSkse is not null,
            SkseLog.Read(Path.Combine(skseFolder, "skse64.log"), startedUtc), CrashInfo.Find(skseFolder, startedUtc, endedUtc), state.LastGood,
            CanRunScripts ? ScriptRuntime.ReadStatus(skseFolder, startedUtc) : null, CanRunScripts,
            ModsWithUnfittingPlugins.Select(mod => (mod, UnfittingPluginsOf(mod))).ToList());
        JsonFile.Write(PlayFile, state with { Report = report, LastGood = report.IsGood ? ActiveMods : state.LastGood });
        Log.Write($"Spielbericht: {(report.Crashed ? "abgestürzt" : "beendet")}. {string.Join(" ", report.Findings.Select(finding => finding.Text))}");
        return report;
    }

    /// <summary>Der Ordner, in dem Skyrim mit dem aktiven Profil speichert.</summary>
    public string SaveFolder => _profiles.SaveFolder(_profiles.Active);

    public SaveBackups? Saves => _savesRoot is null ? null : new SaveBackups(Path.Combine(_savesRoot, _profiles.Active.Id));

    private List<ModEntry> EntriesOf(Profile profile)
    {
        var items = Read(profile).Mods;
        var mods = _library.Mods.ToDictionary(mod => mod.Id);
        var known = items.Where(item => mods.ContainsKey(item.Id)).Select(item => new ModEntry(mods[item.Id], item.Enabled)).ToList();
        var rest = mods.Values.ExceptBy(items.Select(item => item.Id), mod => mod.Id)
            .OrderBy(mod => mod.Imported).Select(mod => new ModEntry(mod, false));
        return known.Concat(rest).ToList();
    }

    private void Save(IReadOnlyList<ModEntry> entries) => Write(Read(_profiles.Active) with
    {
        Mods = entries.Select(entry => new Item(entry.Mod.Id, entry.Enabled)).ToList(),
    });

    private string ListFile(Profile profile) => Path.Combine(_profiles.ProfileFolder(profile), ListName);

    private ModList Read(Profile profile)
    {
        var list = JsonFile.Read<ModList>(ListFile(profile)) ?? new ModList([], []);
        return list is { Mods: not null, Plugins: not null }
            ? list
            : throw new InvalidDataException($"Die Datei ist beschädigt: {ListFile(profile)}");
    }

    private void Write(ModList list)
    {
        JsonFile.Write(ListFile(_profiles.Active), list);
        _writes++;
    }
}
