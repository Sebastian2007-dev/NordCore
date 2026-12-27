using System.Security.Cryptography;
using System.Text;

namespace NordCore.Core;

/// <summary>Eine Mod im aktiven Profil.</summary>
public sealed record ModEntry(Mod Mod, bool Enabled);

/// <summary>Verbindet Mod-Ablage, Profil und Spielordner. Weiter unten stehende Mods gewinnen bei gleichen Dateien.</summary>
public sealed class ModManager
{
    internal const string ListName = "mods.json";

    private readonly ProfileStore _profiles;
    private readonly ModLibrary _library;
    private readonly ModDeployer _deployer;

    private sealed record Item(string Id, bool Enabled);

    // Plugins: die zuletzt eingetragenen. Nur sie darf NordCore wieder aus Plugins.txt entfernen.
    private sealed record ModList(List<Item> Mods, List<string> Plugins);

    public ModManager(ProfileStore profiles, ModLibrary library, ModDeployer deployer, Version? gameVersion = null)
    {
        GameVersion = gameVersion;
        _profiles = profiles;
        _library = library;
        _deployer = deployer;
    }

    public static ModManager Open(GameInstallation game, ProfileStore profiles)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NordCore");
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(game.Folder.TrimEnd('\\').ToLowerInvariant())))[..16];
        return new ModManager(
            profiles,
            new ModLibrary(Path.Combine(root, "mods")),
            new ModDeployer(game.Folder, Path.Combine(root, "deployed", key + ".json"), Path.Combine(root, "replaced")),
            game.Version);
    }

    public Version? GameVersion { get; }

    /// <summary>Das im Profil aktive SKSE, das auch zur Spielversion passt.</summary>
    public Mod? ActiveSkse => Mods.LastOrDefault(entry => entry.Enabled && IsFittingSkse(entry.Mod))?.Mod;

    /// <summary>Ein schon importiertes SKSE, das zur Spielversion passt.</summary>
    public Mod? FittingSkse => _library.Mods.LastOrDefault(IsFittingSkse);

    /// <summary>Alle Mods in der Reihenfolge des aktiven Profils. Dort noch unbekannte stehen am Ende.</summary>
    public IReadOnlyList<ModEntry> Mods => EntriesOf(_profiles.Active);

    public Mod Import(ModArchive archive, ModAnalysis analysis, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        // Vorher festhalten, damit die neue Mod sicher am Ende steht.
        var entries = Mods;
        return Register(_library.Import(archive, analysis, progress, cancel), entries);
    }

    /// <summary>Entpackt eine Mod mit Auswahl-Installer. Danach folgen OpenInstaller und Import.</summary>
    public UnpackedMod Unpack(ModArchive archive, IProgress<double>? progress = null, CancellationToken cancel = default) =>
        _library.Unpack(archive, progress, cancel);

    public FomodInstaller OpenInstaller(UnpackedMod unpacked) => FomodInstaller.Load(unpacked.Folder, StateOf, GameVersion);

    public Mod Import(UnpackedMod unpacked, ModAnalysis resolved)
    {
        var entries = Mods;
        return Register(_library.Import(unpacked, resolved), entries);
    }

    private FomodFileState StateOf(string file)
    {
        if (file.StartsWith("data/", StringComparison.OrdinalIgnoreCase))
        {
            file = file["data/".Length..];
        }

        bool Contains(Mod mod) => mod.Files.Contains(file, StringComparer.OrdinalIgnoreCase);
        return Mods.Any(entry => entry.Enabled && Contains(entry.Mod)) || _deployer.HasForeign(file) ? FomodFileState.Active
            : _library.Mods.Any(Contains) ? FomodFileState.Inactive
            : FomodFileState.Missing;
    }

    private Mod Register(Mod mod, IReadOnlyList<ModEntry> entries)
    {
        // SKSE steht vorn, damit Mods seine Skripte ersetzen können und nicht umgekehrt.
        var entry = new ModEntry(mod, false);
        Save(mod.IsSkse ? [entry, .. entries] : [.. entries, entry]);
        Log.Write($"Mod importiert: {mod.Name} ({mod.Files.Count} Dateien)");
        return mod;
    }

    /// <summary>Schaltet eine Mod im aktiven Profil um. Schlägt es fehl, gilt wieder der bisherige Stand.</summary>
    public void SetEnabled(Mod mod, bool enabled)
    {
        // Es kann nur ein SKSE geben, ein neues löst das alte ab.
        Change(Mods.Select(entry =>
            entry.Mod.Id == mod.Id ? entry with { Enabled = enabled }
            : enabled && mod.IsSkse && entry.Mod.IsSkse ? entry with { Enabled = false }
            : entry).ToList());
        Log.Write($"Mod {(enabled ? "aktiviert" : "deaktiviert")}: {mod.Name}, Profil {_profiles.Active.Name}");
    }

    /// <summary>Verschiebt eine Mod um eine Stelle: -1 nach oben, 1 nach unten.</summary>
    public void Move(Mod mod, int step)
    {
        var entries = Mods.ToList();
        var index = entries.FindIndex(entry => entry.Mod.Id == mod.Id);
        if (index + step >= 0 && index + step < entries.Count)
        {
            (entries[index], entries[index + step]) = (entries[index + step], entries[index]);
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
    public void Sync()
    {
        var entries = Mods;
        if (Problems(entries).FirstOrDefault() is { } problem)
        {
            throw new InvalidDataException(problem);
        }

        Deploy(entries);
    }

    private void Change(List<ModEntry> entries)
    {
        var previous = Mods;
        // Ein schon vorher bestehender Mangel darf das Abschalten anderer Mods nicht verhindern.
        if (Problems(entries).Except(Problems(previous)).FirstOrDefault() is { } problem)
        {
            throw new InvalidDataException(problem);
        }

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

    private void Deploy(IReadOnlyList<ModEntry> entries)
    {
        var active = entries.Where(entry => entry.Enabled).Select(entry => entry.Mod).ToList();
        var files = new Dictionary<string, DeployFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in active)
        {
            foreach (var file in mod.Files)
            {
                files[file] = new DeployFile(file, mod.Id, _library.FileOf(mod, file));
            }
        }

        _deployer.Sync(files.Values);

        // Bei gleichnamigen Plugins gilt das der letzten Mod, denn nur dieses liegt im Spielordner.
        var plugins = active.SelectMany(mod => mod.Plugins.Where(plugin => files[plugin.Name].ModId == mod.Id));
        var sorted = PluginList.Sort(plugins);
        var list = Read(_profiles.Active);
        // Erst die Vereinigung merken: Bricht das Schreiben ab, bleibt bekannt, welche Zeilen von NordCore sind.
        Write(list with { Plugins = list.Plugins.Union(sorted, StringComparer.OrdinalIgnoreCase).ToList() });
        PluginList.Update(_profiles.PluginsFile, list.Plugins, sorted);
        Write(list with { Plugins = sorted });
    }

    private bool IsFittingSkse(Mod mod) => mod.IsSkse && Skse.Fits(mod.Files, GameVersion);

    private IEnumerable<string> Problems(IReadOnlyList<ModEntry> entries) => entries
        .Where(entry => entry.Enabled && entry.Mod.IsSkse && !IsFittingSkse(entry.Mod))
        .Select(entry => $"SKSE {entry.Mod.Version} passt nicht zu Skyrim {GameVersion!.ToString(3)}. Richte unter Mods die passende Version ein oder schalte SKSE aus.")
        .Concat(MissingMasters(entries));

    private IEnumerable<string> MissingMasters(IReadOnlyList<ModEntry> entries)
    {
        var active = entries.Where(entry => entry.Enabled).Select(entry => entry.Mod).ToList();
        var available = _deployer.ForeignPlugins()
            .Concat(active.SelectMany(mod => mod.Plugins).Select(plugin => plugin.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return from mod in active
               from plugin in mod.Plugins
               from master in plugin.Masters
               where !available.Contains(master)
               select $"„{mod.Name}“ braucht {master}, das aber nicht aktiv ist. Skyrim würde damit abstürzen.";
    }

    private List<ModEntry> EntriesOf(Profile profile)
    {
        var items = Read(profile).Mods;
        var known = items.SelectMany(item => _library.Mods.Where(mod => mod.Id == item.Id)
            .Select(mod => new ModEntry(mod, item.Enabled)));
        var rest = _library.Mods.Where(mod => items.All(item => item.Id != mod.Id))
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

    private void Write(ModList list) => JsonFile.Write(ListFile(_profiles.Active), list);
}
