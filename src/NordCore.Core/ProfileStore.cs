using System.Text.Json;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>Ein Spielprofil. SharedSavePath ist der Spielstand-Ordner, der ohne eigene Spielstände gilt.</summary>
public sealed record Profile(string Id, string Name, string SharedSavePath);

/// <summary>
/// Verwaltet Profile. Die Dateien im Skyrim-Ordner gehören immer dem aktiven Profil;
/// beim Wechsel werden sie dort gesichert und die des neuen Profils eingesetzt.
/// </summary>
public sealed class ProfileStore
{
    public const int MaxNameLength = 40;

    private const string DefaultSavePath = @"Saves\";
    private static readonly IniKey SavePathKey = new("General", "SLocalSavePath");
    private static readonly string[] RequiredFiles = ["Skyrim.ini", "SkyrimPrefs.ini"];

    private readonly string _root;
    private readonly string _iniFolder;
    private readonly (string Name, string LivePath)[] _files;
    private State _state;

    // Pending: Ziel eines begonnenen Wechsels. Steht es nach einem Absturz noch da, wird er vollendet.
    private sealed record State(string Active, string? Pending, List<Profile> Profiles);

    private ProfileStore(string root, string iniFolder, string pluginFolder, State state)
    {
        _root = root;
        _iniFolder = iniFolder;
        _state = state;
        _files =
        [
            ("Skyrim.ini", Path.Combine(iniFolder, "Skyrim.ini")),
            ("SkyrimPrefs.ini", Path.Combine(iniFolder, "SkyrimPrefs.ini")),
            ("SkyrimCustom.ini", Path.Combine(iniFolder, "SkyrimCustom.ini")),
            ("Plugins.txt", Path.Combine(pluginFolder, "Plugins.txt")),
            ("loadorder.txt", Path.Combine(pluginFolder, "loadorder.txt")),
        ];
    }

    public IReadOnlyList<Profile> Profiles => _state.Profiles;

    public Profile Active => Find(_state.Active);

    internal string PluginsFile => _files.First(file => file.Name == "Plugins.txt").LivePath;

    /// <summary>Öffnet die Profile zum Store. Beim ersten Mal wird der vorhandene Stand zu "Vanilla".</summary>
    public static ProfileStore Open(GameStore store)
    {
        var iniFolder = GraphicsSettings.SettingsFolder(store);
        var name = Path.GetFileName(iniFolder);
        return Open(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NordCore", "profiles", name),
            iniFolder,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name));
    }

    public static ProfileStore Open(string root, string iniFolder, string pluginFolder)
    {
        var stateFile = Path.Combine(root, "profiles.json");
        if (!File.Exists(stateFile))
        {
            var vanilla = new Profile(NewId(), "Vanilla", ReadSavePath(Path.Combine(iniFolder, "Skyrim.ini")));
            var created = new ProfileStore(root, iniFolder, pluginFolder, new State(vanilla.Id, null, [vanilla]));
            created.Capture(vanilla);
            created.SaveState();
            return created;
        }

        var opened = new ProfileStore(root, iniFolder, pluginFolder, ReadState(stateFile));
        opened.FinishPending();
        return opened;
    }

    // Vor jeder Änderung: Sonst würde ein halb gewechselter Stand als Profil gesichert.
    private void FinishPending()
    {
        if (_state.Pending is { } pending)
        {
            Log.Write($"Unterbrochener Profilwechsel wird abgeschlossen: {Find(pending).Name}");
            CompleteSwitch(Find(pending));
        }
    }

    /// <summary>Prüft einen Namen; liefert null, wenn er verwendbar ist.</summary>
    public string? CheckName(string name, Profile? renamed = null)
    {
        name = name.Trim();
        if (name.Length == 0)
        {
            return "Bitte gib einen Namen ein.";
        }

        if (name.Length > MaxNameLength)
        {
            return $"Der Name darf höchstens {MaxNameLength} Zeichen lang sein.";
        }

        return _state.Profiles.Any(profile =>
            profile.Id != renamed?.Id && profile.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))
            ? "Ein Profil mit diesem Namen gibt es schon."
            : null;
    }

    /// <summary>Legt ein Profil als Kopie des aktiven an, mit eigenem Spielstand-Ordner.</summary>
    public Profile Create(string name)
    {
        RequireValidName(name, null);
        FinishPending();
        var profile = new Profile(NewId(), name.Trim(), Active.SharedSavePath);
        Capture(profile);
        foreach (var list in new[] { ModManager.ListName, ModManager.BodyName, ModManager.OrderName, ModManager.SettingsName })
        {
            CopyOrDelete(Path.Combine(ProfileFolder(Active), list), Path.Combine(ProfileFolder(profile), list));
        }

        SetOwnSaves(profile, true);
        _state.Profiles.Add(profile);
        SaveState();
        return profile;
    }

    public void Rename(Profile profile, string name)
    {
        RequireValidName(name, profile);
        _state.Profiles[_state.Profiles.FindIndex(p => p.Id == profile.Id)] = Find(profile.Id) with { Name = name.Trim() };
        SaveState();
    }

    /// <summary>Löscht die Einstellungen eines inaktiven Profils. Vorhandene Spielstände bleiben liegen.</summary>
    public void Delete(Profile profile)
    {
        if (profile.Id == _state.Active)
        {
            throw new InvalidOperationException("Das aktive Profil kann nicht gelöscht werden.");
        }

        _state.Profiles.RemoveAll(p => p.Id == profile.Id);
        SaveState();
        Directory.Delete(ProfileFolder(profile), recursive: true);

        var saves = Path.Combine(_iniFolder, OwnSavePath(profile));
        if (Directory.Exists(saves) && !Directory.EnumerateFileSystemEntries(saves).Any())
        {
            Directory.Delete(saves);
        }
    }

    /// <summary>Wechselt das Profil. Schlägt es fehl, gilt wieder das bisherige.</summary>
    public void Activate(Profile target)
    {
        FinishPending();
        var previous = Active;
        if (target.Id == previous.Id)
        {
            return;
        }

        RequireComplete(target);
        Capture(previous);
        _state = _state with { Pending = target.Id };
        SaveState();
        try
        {
            CompleteSwitch(target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _state = _state with { Pending = previous.Id };
            SaveState();
            CompleteSwitch(previous);
            throw;
        }
    }

    public bool HasOwnSaves(Profile profile) =>
        ReadSavePath(CurrentSkyrimIni(profile)).Equals(OwnSavePath(profile), StringComparison.OrdinalIgnoreCase);

    /// <summary>Stellt nur um, welchen Ordner Skyrim benutzt. Spielstände werden nie verschoben.</summary>
    public void SetOwnSaves(Profile profile, bool own)
    {
        FinishPending();
        var file = CurrentSkyrimIni(profile);
        var ini = IniFile.Load(file);
        ini.Set(SavePathKey, own ? OwnSavePath(profile) : profile.SharedSavePath);
        if (own)
        {
            Directory.CreateDirectory(Path.Combine(_iniFolder, OwnSavePath(profile)));
        }

        ini.Save(file);
    }

    /// <summary>Der Ordner, in dem Skyrim mit diesem Profil speichert.</summary>
    public string SaveFolder(Profile profile) => Path.GetFullPath(Path.Combine(_iniFolder, ReadSavePath(CurrentSkyrimIni(profile))));

    private static string OwnSavePath(Profile profile) => $@"Saves\NordCore-{profile.Id}\";

    private static string ReadSavePath(string skyrimIni) =>
        IniFile.Load(skyrimIni).Get(SavePathKey) is { Length: > 0 } path ? path : DefaultSavePath;

    private string CurrentSkyrimIni(Profile profile) =>
        Path.Combine(profile.Id == _state.Active ? _iniFolder : ProfileFolder(profile), "Skyrim.ini");

    private void CompleteSwitch(Profile target)
    {
        RequireComplete(target);
        foreach (var (name, live) in _files)
        {
            CopyOrDelete(Path.Combine(ProfileFolder(target), name), live);
        }

        _state = _state with { Active = target.Id, Pending = null };
        SaveState();
    }

    private void Capture(Profile profile)
    {
        foreach (var (name, live) in _files)
        {
            CopyOrDelete(live, Path.Combine(ProfileFolder(profile), name));
        }
    }

    private void RequireComplete(Profile profile)
    {
        if (RequiredFiles.FirstOrDefault(name => !File.Exists(Path.Combine(ProfileFolder(profile), name))) is { } missing)
        {
            throw new InvalidDataException($"Das Profil „{profile.Name}“ ist unvollständig, {missing} fehlt.");
        }
    }

    private void RequireValidName(string name, Profile? renamed)
    {
        if (CheckName(name, renamed) is { } error)
        {
            throw new ArgumentException(error);
        }
    }

    // Kopiert nur den Inhalt, damit ein Schreibschutz nicht mitwandert.
    private static void CopyOrDelete(string source, string target)
    {
        if (!File.Exists(source))
        {
            File.Delete(target);
            return;
        }

        WriteAtomic(target, File.ReadAllBytes(source));
    }

    private static void WriteAtomic(string file, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + ".nordcore-tmp";
        File.WriteAllBytes(temp, content);
        try
        {
            File.Move(temp, file, overwrite: true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    internal string ProfileFolder(Profile profile) => Path.Combine(_root, profile.Id);

    private Profile Find(string id) => _state.Profiles.First(profile => profile.Id == id);

    private void SaveState() =>
        WriteAtomic(Path.Combine(_root, "profiles.json"), JsonSerializer.SerializeToUtf8Bytes(_state));

    private static State ReadState(string file)
    {
        State? state;
        try
        {
            state = JsonSerializer.Deserialize<State>(File.ReadAllBytes(file));
        }
        catch (JsonException)
        {
            state = null;
        }

        // Aus der ID entstehen Ordnerpfade, deshalb nur das eigene Format zulassen.
        if (state?.Profiles is null
            || state.Profiles.Any(p => p is not { Id: not null, Name: not null, SharedSavePath: not null } || !Regex.IsMatch(p.Id, "^[0-9a-f]{8}$"))
            || state.Profiles.All(p => p.Id != state.Active)
            || (state.Pending is not null && state.Profiles.All(p => p.Id != state.Pending)))
        {
            throw new InvalidDataException($"Die Profilliste ist beschädigt: {file}");
        }

        return state;
    }

    private static string NewId() => Guid.NewGuid().ToString("N")[..8];
}
