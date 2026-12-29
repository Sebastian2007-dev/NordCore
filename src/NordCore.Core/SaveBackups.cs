using System.Globalization;

namespace NordCore.Core;

/// <summary>Eine Sicherung von Spielständen. Reason nennt den Anlass.</summary>
public sealed record SaveBackup(string Id, DateTime Created, string Reason, List<SavedFile> Files)
{
    /// <summary>Der neueste Spielstand darin.</summary>
    public DateTime Newest => Files.Max(file => file.ModifiedUtc).ToLocalTime();

    public int Saves => Files.Count(file => file.Name.EndsWith(".ess", StringComparison.OrdinalIgnoreCase));

    public long Size => Files.Sum(file => file.Size);
}

public sealed record SavedFile(string Name, long Size, DateTime ModifiedUtc);

/// <summary>Kopiert die neuesten Spielstände eines Profils und holt sie auf Wunsch zurück.</summary>
public sealed class SaveBackups(string root)
{
    /// <summary>So viele Spielstände enthält eine Sicherung.</summary>
    public const int MaxSaves = 10;

    /// <summary>So viele Sicherungen bleiben je Profil, ältere löscht NordCore.</summary>
    public const int MaxBackups = 10;

    private const string InfoName = "backup.json";
    private const string StagingName = ".staging";
    private const string IdFormat = "yyyy-MM-dd HH-mm-ss-fff";
    private const long SpaceReserve = 1L << 30;

    /// <summary>Alle Sicherungen, die neueste zuerst.</summary>
    public IReadOnlyList<SaveBackup> List()
    {
        var backups = new List<SaveBackup>();
        foreach (var folder in Directory.Exists(root) ? Directory.GetDirectories(root) : [])
        {
            if (!DateTime.TryParseExact(Path.GetFileName(folder), IdFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                continue;
            }

            try
            {
                if (JsonFile.Read<SaveBackup>(Path.Combine(folder, InfoName)) is { Files.Count: > 0, Reason: not null } backup
                    && backup.Files.All(file => file?.Name is { Length: > 0 } name && Path.GetFileName(name) == name))
                {
                    backups.Add(backup with { Id = Path.GetFileName(folder) });
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Log.Write($"Sicherung nicht lesbar: {folder}: {e.Message}");
            }
        }

        return backups.OrderByDescending(backup => backup.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>Sichert die neuesten Spielstände. Null, wenn es keine gibt oder sie schon genauso gesichert sind.</summary>
    public SaveBackup? Create(string saveFolder, string reason) => Create(saveFolder, reason, [], null);

    private SaveBackup? Create(string saveFolder, string reason, IReadOnlyCollection<string> also, string? keep)
    {
        if (!Directory.Exists(saveFolder))
        {
            return null;
        }

        var all = new DirectoryInfo(saveFolder).GetFiles();
        var wanted = all.Where(file => IsSave(file.Name)).OrderByDescending(file => file.LastWriteTimeUtc).Take(MaxSaves)
            .Select(file => Path.GetFileNameWithoutExtension(file.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Neben jedem Spielstand liegen die Daten der Mods: von SKSE und von NordCores eigenen Skripten.
        var files = all.Where(file => also.Contains(file.Name, StringComparer.OrdinalIgnoreCase)
                || (file.Extension.ToLowerInvariant() is ".ess" or ".skse" or ".nordcore" && wanted.Contains(Path.GetFileNameWithoutExtension(file.Name))))
            .Select(file => new SavedFile(file.Name, file.Length, file.LastWriteTimeUtc)).OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var known = List();
        if (files.Count == 0 || known.Any(backup => files.All(backup.Files.Contains)))
        {
            return null;
        }

        var free = new DriveInfo(Path.GetFullPath(root)).AvailableFreeSpace;
        if (files.Sum(file => file.Size) > free - SpaceReserve)
        {
            throw new IOException("Für eine Sicherung der Spielstände ist zu wenig Speicherplatz frei.");
        }

        var staging = Path.Combine(root, StagingName);
        ModLibrary.TryDelete(staging);
        Directory.CreateDirectory(staging);
        var created = DateTime.Now;
        while (Directory.Exists(Path.Combine(root, created.ToString(IdFormat, CultureInfo.InvariantCulture))))
        {
            created = created.AddMilliseconds(1);
        }

        var backup = new SaveBackup(created.ToString(IdFormat, CultureInfo.InvariantCulture), created, reason, files);
        try
        {
            files.ForEach(file => File.Copy(Path.Combine(saveFolder, file.Name), Path.Combine(staging, file.Name)));
            JsonFile.Write(Path.Combine(staging, InfoName), backup);
            Directory.Move(staging, Path.Combine(root, backup.Id));
        }
        catch
        {
            ModLibrary.TryDelete(staging);
            throw;
        }

        Log.Write($"Spielstände gesichert: {backup.Saves}, {reason}");
        foreach (var old in known.Where(old => old.Id != keep).Skip(MaxBackups - 1))
        {
            ModLibrary.TryDelete(Path.Combine(root, old.Id));
        }

        return backup;
    }

    /// <summary>Dateien, die beim Zurückholen durch einen anderen Stand ersetzt würden.</summary>
    public static IReadOnlyList<string> Replaced(SaveBackup backup, string saveFolder) => backup.Files
        .Where(file => new FileInfo(Path.Combine(saveFolder, file.Name)) is { Exists: true } current
            && (current.Length != file.Size || current.LastWriteTimeUtc != file.ModifiedUtc))
        .Select(file => file.Name).ToList();

    /// <summary>Holt die Spielstände zurück. Was dabei ersetzt wird, sichert NordCore vorher. Andere bleiben unberührt.</summary>
    public void Restore(SaveBackup backup, string saveFolder)
    {
        var folder = Path.Combine(root, backup.Id);
        if (backup.Files.FirstOrDefault(file => !File.Exists(Path.Combine(folder, file.Name))) is { } missing)
        {
            throw new InvalidDataException($"Die Sicherung ist unvollständig, {missing.Name} fehlt.");
        }

        if (Replaced(backup, saveFolder) is { Count: > 0 } replaced)
        {
            Create(saveFolder, "Vor dem Zurückholen", replaced, backup.Id);
        }

        Directory.CreateDirectory(saveFolder);
        foreach (var file in backup.Files)
        {
            var target = Path.Combine(saveFolder, file.Name);
            var temp = target + ".nordcore-tmp";
            File.Copy(Path.Combine(folder, file.Name), temp, overwrite: true);
            File.Move(temp, target, overwrite: true);
        }

        Log.Write($"Spielstände zurückgeholt: {backup.Saves} vom {backup.Created:dd.MM.yyyy HH:mm}");
    }

    private static bool IsSave(string name) => name.EndsWith(".ess", StringComparison.OrdinalIgnoreCase);
}
