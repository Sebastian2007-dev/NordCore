using System.ComponentModel;
using System.Diagnostics;

namespace NordCore.Core;

/// <summary>Ein Programm, das Körper und Kleidung in einer gewählten Form baut.</summary>
public interface IBodyTool
{
    bool IsInstalled { get; }

    string Version { get; }

    /// <summary>Ordner mit den Dateien des Programms.</summary>
    string Folder { get; }

    /// <summary>Startet die Kopie in folder, die schon alle Mods und Einstellungen enthält.</summary>
    void Run(string folder, IReadOnlyList<string> arguments, CancellationToken cancel);
}

/// <summary>
/// BodySlide (GPL-3.0). Fertige Programme gibt es nur auf Nexus, deshalb lädt der Nutzer es selbst herunter.
/// Es läuft unsichtbar auf einem eigenen Desktop.
/// </summary>
public sealed class BodySlideTool(string root) : IBodyTool
{
    public const string DownloadPage = "https://www.nexusmods.com/skyrimspecialedition/mods/201?tab=files";

    private const string ProgramName = "BodySlide.exe";

    // Erst ab dieser Ausgabe baut BodySlide ohne Rückfragen.
    private static readonly Version Oldest = new(6, 2);

    public string Folder { get; } = Path.Combine(root, "program");

    public bool IsInstalled => File.Exists(Path.Combine(Folder, ProgramName));

    public string Version => ReadVersion(Folder)?.ToString() ?? "";

    /// <summary>Sucht in einem Ordner nach einem heruntergeladenen BodySlide.</summary>
    /// <summary>Die Seite von CBBE, dem Körper, auf dem die meisten Körper-Mods aufbauen.</summary>
    public const string BodyPage = "https://www.nexusmods.com/skyrimspecialedition/mods/198?tab=files";

    public static DownloadWatcher BodyDownloads(string folder) => new(
        folder,
        name => name.Contains("Caliente", StringComparison.OrdinalIgnoreCase),
        archive => archive.Files.Any(file => file.Path.Contains("/SliderPresets/", StringComparison.OrdinalIgnoreCase)));

    public static DownloadWatcher Downloads(string folder) => new(
        folder, name => name.Contains("bodyslide", StringComparison.OrdinalIgnoreCase), archive => FindProgram(archive) is not null);

    /// <exception cref="InvalidDataException">Das Archiv enthält kein passendes BodySlide.</exception>
    public void Install(string file)
    {
        var work = Path.Combine(root, $".work-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(work);
            using (var archive = ModArchive.Open(file))
            {
                var prefix = FindProgram(archive) ?? throw new InvalidDataException("In diesem Archiv steckt kein BodySlide.");
                // Outfit Studio ist ein Editor für Modautoren und wird hier nicht gebraucht.
                archive.Extract(archive.Files.Select(item => item.Path)
                    .Where(path => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !path.EndsWith("/OutfitStudio.exe", StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(path => path, path => path[prefix.Length..]), work);
            }

            if (ReadVersion(work) is not { } version || version < Oldest)
            {
                throw new InvalidDataException($"Dieses BodySlide ist zu alt. NordCore braucht mindestens Version {Oldest}.");
            }

            ModLibrary.TryDelete(Folder);
            Directory.Move(work, Folder);
            Log.Write($"BodySlide {version} eingerichtet.");
        }
        finally
        {
            ModLibrary.TryDelete(work);
        }
    }

    // Liefert den Ordner im Archiv, in dem BodySlide liegt.
    private static string? FindProgram(ModArchive archive) => archive.Files.Select(file => file.Path)
        .Where(path => $"/{path}".EndsWith($"/{ProgramName}", StringComparison.OrdinalIgnoreCase))
        .Select(path => path[..^ProgramName.Length]).MinBy(path => path.Length);

    private static Version? ReadVersion(string folder)
    {
        var file = Path.Combine(folder, ProgramName);
        return File.Exists(file) && System.Version.TryParse(FileVersionInfo.GetVersionInfo(file).ProductVersion, out var version) ? version : null;
    }

    public void Run(string folder, IReadOnlyList<string> arguments, CancellationToken cancel)
    {
        try
        {
            // Der Rückgabewert sagt nichts aus, das Ergebnis steht im Protokoll.
            HiddenProcess.Run(Path.Combine(folder, ProgramName), arguments, folder, TimeSpan.FromMinutes(10), cancel);
        }
        catch (Exception e) when (e is Win32Exception or TimeoutException)
        {
            throw new InvalidDataException($"BodySlide konnte die Körperform nicht bauen: {e.Message}", e);
        }
    }
}
