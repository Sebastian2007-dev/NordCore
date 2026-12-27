namespace NordCore.Core;

/// <summary>Sucht in einem Ordner nach einem heruntergeladenen Archiv.</summary>
/// <param name="maybe">Schnelle Vorauswahl nach dem Dateinamen.</param>
/// <param name="fits">Prüft den Inhalt.</param>
public class DownloadWatcher(string folder, Func<string, bool> maybe, Func<ModArchive, bool> fits)
{
    private readonly HashSet<string> _checked = [];

    /// <summary>Zum wiederholten Aufruf gedacht. Unveränderte Dateien werden nur einmal geprüft.</summary>
    public string? Find()
    {
        try
        {
            return !Directory.Exists(folder) ? null : new DirectoryInfo(folder).EnumerateFiles()
                .Where(file => file.Extension.ToLowerInvariant() is ".7z" or ".zip" or ".rar" && maybe(file.Name))
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .FirstOrDefault(file => _checked.Add($"{file.Name}|{file.Length}|{file.LastWriteTimeUtc.Ticks}") && IsFitting(file.FullName))
                ?.FullName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private bool IsFitting(string file)
    {
        try
        {
            using var archive = ModArchive.Open(file);
            return fits(archive);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }
}
