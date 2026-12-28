using System.Runtime.InteropServices;

namespace NordCore.Core;

/// <summary>Eine Datei, die im Spiel liegen soll. Target ist der Pfad unter Data oder nach "@game/" der im Spielordner.</summary>
public sealed record DeployFile(string Target, string ModId, string Source);

/// <summary>
/// Setzt Mod-Dateien in Skyrims Data-Ordner ein und nimmt sie wieder heraus. Ein Verzeichnis hält fest,
/// was von NordCore stammt. Nur das wird je verändert, fremde Dateien bleiben unberührt.
/// </summary>
public sealed class ModDeployer
{
    // Große Spieldateien ändert niemand direkt, sie werden nur verlinkt und belegen keinen Platz doppelt.
    // Alles andere wird kopiert, damit Änderungen im Spielordner das Original in der Ablage nicht treffen.
    private static readonly HashSet<string> LinkedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bsa", ".dds", ".nif", ".hkx", ".tri", ".wav", ".xwm", ".fuz", ".btr", ".bto", ".pex",
    };

    private readonly string _data;
    private readonly string _stateFile;
    private readonly string _replaced;
    private volatile int _done;
    private volatile int _total;

    private sealed record Entry(string Target, string ModId, long Size, DateTime Modified);

    // Pending: Eine Änderung wurde begonnen. Files enthält dann den alten und den neuen Stand zugleich.
    private sealed record State(bool Pending, List<Entry> Files, List<string> Folders);

    /// <param name="replaced">Hierhin kommen Dateien, die nach dem Einsetzen verändert wurden.</param>
    public ModDeployer(string gameFolder, string stateFile, string replaced)
    {
        _data = Path.Combine(Path.GetFullPath(gameFolder), "Data");
        _stateFile = stateFile;
        _replaced = replaced;
    }

    public string DataFolder => _data;

    /// <summary>Wie viele Dateien gerade eingesetzt oder entfernt sind. Null, wenn nichts läuft.</summary>
    public (int Done, int Total)? Progress => _total is > 0 and var total ? (_done, total) : null;

    /// <summary>Plugins in Data, die nicht von NordCore stammen, also Skyrim selbst und die Creations.</summary>
    public IReadOnlySet<string> ForeignPlugins()
    {
        var own = Load().Files.Select(file => file.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Directory.EnumerateFiles(_data).Select(file => Path.GetFileName(file))
            .Where(file => ModAnalysis.IsPlugin(file) && !own.Contains(file)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Liegt die Datei in Data, ohne von NordCore zu stammen?</summary>
    public bool HasForeign(string path) =>
        File.Exists(Path.Combine(_data, path)) && Load().Files.All(file => !file.Target.Equals(path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Bringt den Data-Ordner auf genau diesen Stand. Jede Zieldatei darf nur einmal vorkommen.</summary>
    /// <exception cref="InvalidDataException">Eine fremde Datei ist im Weg. Dann wurde nichts verändert.</exception>
    public void Sync(IReadOnlyCollection<DeployFile> wanted)
    {
        var state = Load();
        var known = state.Files.ToLookup(file => file.Target, StringComparer.OrdinalIgnoreCase);
        var target = wanted.ToDictionary(file => file.Target, StringComparer.OrdinalIgnoreCase);

        // Nach einem Abbruch ist unklar, welcher Stand vorliegt, deshalb wird dann alles neu eingesetzt.
        bool IsInPlace(DeployFile file) =>
            !state.Pending && known[file.Target].Any(entry => entry.ModId == file.ModId) && File.Exists(PathOf(file.Target));

        var add = wanted.Where(file => !IsInPlace(file)).ToList();
        var remove = known.Where(group => !target.TryGetValue(group.Key, out var file) || !IsInPlace(file)).ToList();
        if (add.Count == 0 && remove.Count == 0)
        {
            return;
        }

        RequireNoForeignFiles(add.Where(file => !known.Contains(file.Target)));
        var added = add.ToDictionary(file => file, file => Describe(file));
        var folders = state.Folders.Union(NewFolders(add), StringComparer.OrdinalIgnoreCase).ToList();
        Save(new State(true, [.. state.Files, .. added.Values], folders));

        var rescue = Path.Combine(_replaced, $"{DateTime.Now:yyyy-MM-dd HH-mm-ss}");
        _done = 0;
        _total = remove.Count + add.Count;
        try
        {
            Workers.Run(remove, Workers.Count, default, group =>
            {
                TakeOut(group.Key, group, rescue);
                Interlocked.Increment(ref _done);
            });
            Workers.Run(add, Workers.Count, default, file =>
            {
                Place(file.Source, PathOf(file.Target));
                Interlocked.Increment(ref _done);
            });
        }
        finally
        {
            _total = 0;
        }

        var kept = state.Files.Where(entry => target.TryGetValue(entry.Target, out var file) && !added.ContainsKey(file));
        Save(new State(false, [.. kept, .. added.Values], RemoveEmptyFolders(folders, target.Keys)));
    }

    private void RequireNoForeignFiles(IEnumerable<DeployFile> files)
    {
        var blocked = files.Select(file => file.Target)
            .Where(path => Path.Exists(PathOf(path)) || Parents(path).Any(folder => File.Exists(PathOf(folder)))).ToList();
        if (blocked.Count > 0)
        {
            var more = blocked.Count > 3 ? $" und {blocked.Count - 3} weitere" : "";
            throw new InvalidDataException(
                $"Im Spielordner liegen schon Dateien, die nicht von NordCore stammen und nicht überschrieben werden: "
                + $"{string.Join(", ", blocked.Take(3))}{more}");
        }
    }

    private static Entry Describe(DeployFile file)
    {
        var info = new FileInfo(file.Source);
        return info.Exists
            ? new Entry(file.Target, file.ModId, info.Length, info.LastWriteTimeUtc)
            : throw new InvalidDataException($"In der Mod-Ablage fehlt eine Datei: {file.Source}");
    }

    private void TakeOut(string path, IEnumerable<Entry> entries, string rescue)
    {
        var info = new FileInfo(PathOf(path));
        if (!info.Exists)
        {
            return;
        }

        // Zwei Sekunden Spielraum, weil manche Dateisysteme Zeiten nur so grob speichern.
        if (entries.Any(entry => entry.Size == info.Length && (entry.Modified - info.LastWriteTimeUtc).Duration() <= TimeSpan.FromSeconds(2)))
        {
            info.IsReadOnly = false;
            info.Delete();
            return;
        }

        var target = Path.Combine(rescue, path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        info.MoveTo(target);
        Log.Write($"Veränderte Datei gesichert: {target}");
    }

    /// <summary>Verlinkt große Spieldateien und kopiert alles andere.</summary>
    internal static void Place(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (LinkedTypes.Contains(Path.GetExtension(target)))
        {
            LinkOrCopy(source, target);
        }
        else
        {
            File.Copy(source, target);
        }
    }

    /// <summary>Verlinken geht nur auf demselben Laufwerk, sonst wird kopiert.</summary>
    internal static void LinkOrCopy(string source, string target)
    {
        if (!CreateHardLink(target, source, 0))
        {
            File.Copy(source, target);
        }
    }

    private IEnumerable<string> NewFolders(IEnumerable<DeployFile> files) =>
        files.SelectMany(file => Parents(file.Target)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(folder => !Directory.Exists(PathOf(folder)));

    private List<string> RemoveEmptyFolders(List<string> folders, IEnumerable<string> targets)
    {
        var used = targets.SelectMany(Parents).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders.Where(folder => !used.Contains(folder)).OrderByDescending(folder => folder.Length))
        {
            var path = PathOf(folder);
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path);
            }
        }

        return folders.Where(folder => Directory.Exists(PathOf(folder))).ToList();
    }

    private static IEnumerable<string> Parents(string path)
    {
        for (var slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
        {
            yield return path[..slash];
        }
    }

    private string PathOf(string path)
    {
        var full = (path + "/").StartsWith(Skse.GameFolderPrefix, StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(Path.GetDirectoryName(_data)!, path.Length < Skse.GameFolderPrefix.Length ? "" : path[Skse.GameFolderPrefix.Length..])
            : Path.Combine(_data, path);
        return full.Replace('/', '\\');
    }

    private State Load()
    {
        var state = JsonFile.Read<State>(_stateFile) ?? new State(false, [], []);
        if (state is not { Files: not null, Folders: not null })
        {
            throw new InvalidDataException($"Die Datei ist beschädigt: {_stateFile}");
        }

        // Nach diesen Pfaden wird gelöscht, deshalb gilt dieselbe Prüfung wie bei fremden Archiven.
        state.Files.ForEach(file => SafePath.Normalize(file.Target));
        state.Folders.ForEach(folder => SafePath.Normalize(folder));
        return state;
    }

    private void Save(State state) => JsonFile.Write(_stateFile, state);

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newFile, string existingFile, nint reserved);
}
