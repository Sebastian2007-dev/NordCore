using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace NordCore.Core;

/// <summary>
/// SKSE erweitert Skyrim und wird von vielen Mods gebraucht. Es darf nicht weiterverbreitet werden,
/// deshalb lädt der Nutzer es selbst von der offiziellen Quelle, NordCore richtet es ein.
/// </summary>
public static class Skse
{
    /// <summary>Dateien mit diesem Anfang gehören neben SkyrimSE.exe statt in den Data-Ordner.</summary>
    internal const string GameFolderPrefix = "@game/";

    public const string LoaderName = "skse64_loader.exe";

    /// <summary>Der Dateiname nennt die einzige Spielversion, mit der SKSE läuft.</summary>
    public static string DllName(Version game) => $"skse64_{game.Major}_{game.Minor}_{game.Build}.dll";

    public static bool IsSkse(IEnumerable<string> targets) =>
        targets.Contains(GameFolderPrefix + LoaderName, StringComparer.OrdinalIgnoreCase);

    public static bool Fits(IEnumerable<string> targets, Version? game) =>
        game is null || targets.Contains(GameFolderPrefix + DllName(game), StringComparer.OrdinalIgnoreCase);

    /// <summary>Mods mit eigenem Programmcode laufen nur mit SKSE.</summary>
    public static bool IsNeededBy(IEnumerable<string> targets) =>
        targets.Any(file => file.StartsWith("skse/plugins/", StringComparison.OrdinalIgnoreCase)
            && file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));

    /// <summary>Offizielle Quelle zur Spielversion, wie auf skse.silverlock.org angegeben (Stand Dezember 2026).</summary>
    public static string DownloadPage(Version? game) => game?.ToString(3) switch
    {
        "1.7.104" => "https://www.nexusmods.com/skyrimspecialedition/mods/30379?tab=files",
        "1.6.1179" => "https://skse.silverlock.org/beta/skse64_2_02_06_gog.7z",
        "1.6.1170" => "https://github.com/ianpatt/skse64/releases/tag/v2.2.6",
        "1.5.97" => "https://skse.silverlock.org/beta/skse64_2_00_20.7z",
        _ => "https://skse.silverlock.org/",
    };

    public static string DownloadFolder =>
        Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders",
            "{374DE290-123F-4565-9164-39C4925E467B}", null) as string
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    /// <summary>Liefert die SKSE-Version aus dem Ordnernamen im Archiv, etwa 2.2.6 aus skse64_2_02_06.</summary>
    internal static string? ReadVersion(string path) =>
        Regex.Match(path, @"skse64_(\d+)_(\d+)_(\d+)[^/]*/", RegexOptions.IgnoreCase) is { Success: true } match
            ? string.Join('.', match.Groups.Values.Skip(1).Select(group => int.Parse(group.Value)))
            : null;
}

/// <summary>Sucht in einem Ordner nach einem heruntergeladenen SKSE, das zum Spiel passt.</summary>
public sealed class SkseDownloads(string folder, Version? game)
{
    private readonly HashSet<string> _checked = [];

    /// <summary>Zum wiederholten Aufruf gedacht. Unveränderte Dateien werden nur einmal geprüft.</summary>
    public string? Find()
    {
        try
        {
            return !Directory.Exists(folder) ? null : new DirectoryInfo(folder).EnumerateFiles()
                .Where(file => file.Extension.ToLowerInvariant() is ".7z" or ".zip" or ".rar"
                    && (file.Name.Contains("skse", StringComparison.OrdinalIgnoreCase) || file.Name.Contains("30379")))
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
            var targets = ModAnalysis.Of(archive).Files.Select(entry => entry.Target).ToList();
            return Skse.IsSkse(targets) && Skse.Fits(targets, game);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }
}
