using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>
/// Sagt SKSE-Erweiterungen, wo sie in welcher Spielversion etwas finden. Viele laufen nur damit.
/// Sie enthält je Spielversion eine Datei.
/// </summary>
public static class AddressLibrary
{
    public const string DownloadPage = "https://www.nexusmods.com/skyrimspecialedition/mods/32444?tab=files";

    /// <summary>Die Datei für diese Spielversion. SKSE setzt die letzte Stelle immer auf 0.</summary>
    public static string FileFor(Version game) =>
        $"skse/plugins/{(game < new Version(1, 6) ? "version" : "versionlib")}-{game.Major}-{game.Minor}-{game.Build}-0.bin";

    /// <summary>Nur die eigenständige Address Library, nicht eine Mod, die eine Kopie mitbringt.</summary>
    public static bool IsAddressLibrary(IEnumerable<string> targets)
    {
        var files = targets.Where(file => !file.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)).ToList();
        return files.Count > 0 && files.All(file => Regex.IsMatch(file, @"^skse/plugins/version(lib)?(-\d+)+\.bin$", RegexOptions.IgnoreCase));
    }

    public static bool Fits(IEnumerable<string> targets, Version? game) =>
        game is null || targets.Contains(FileFor(game), StringComparer.OrdinalIgnoreCase);

    public static DownloadWatcher Downloads(string folder, Version? game) => new(
        folder,
        name => name.Contains("address", StringComparison.OrdinalIgnoreCase) || name.Contains("all in one", StringComparison.OrdinalIgnoreCase) || name.Contains("32444"),
        archive => ModAnalysis.Of(archive).Files.Select(file => file.Target).ToList() is var targets && IsAddressLibrary(targets) && Fits(targets, game));
}
