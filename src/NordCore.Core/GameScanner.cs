using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace NordCore.Core;

/// <summary>Findet Skyrim-Installationen von Steam und GOG.</summary>
public static class GameScanner
{
    public const string SteamAppId = "489830";
    private const string LegendarySteamAppId = "72850";

    public static string? SteamRoot { get; } =
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;

    public static IReadOnlyList<GameInstallation> Scan()
    {
        var steam = SteamRoot is null ? [] : FindSteamFolders(SteamRoot);

        return Collect(
            steam.Select(folder => (folder, GameStore.Steam))
                .Concat(FindGogFolders().Select(folder => (folder, GameStore.Gog))));
    }

    public static bool HasLegendaryEdition() =>
        SteamRoot is not null && FindSteamFolders(SteamRoot, LegendarySteamAppId).Any(GameInstallation.IsLegendary);

    /// <summary>
    /// Behält gültige Installationen, höchstens eine pro Store. So genügt die Frage "Steam oder GOG?".
    /// </summary>
    public static IReadOnlyList<GameInstallation> Collect(IEnumerable<(string Folder, GameStore Store)> candidates)
    {
        var found = new List<GameInstallation>();
        foreach (var (folder, store) in candidates)
        {
            if (found.All(game => game.Store != store)
                && GameInstallation.Inspect(folder, out _) is { } game)
            {
                found.Add(game with { Store = store });
            }
        }

        return found;
    }

    /// <summary>Durchsucht alle Steam-Bibliotheken anhand von libraryfolders.vdf.</summary>
    public static IReadOnlyList<string> FindSteamFolders(string steamRoot, string appId = SteamAppId)
    {
        var libraries = new List<string> { steamRoot };
        libraries.AddRange(ReadValues(Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf"), "path"));

        var folders = new List<string>();
        foreach (var library in libraries)
        {
            var steamApps = Path.Combine(library, "steamapps");
            var manifest = Path.Combine(steamApps, $"appmanifest_{appId}.acf");
            folders.AddRange(ReadValues(manifest, "installdir")
                .Select(name => Path.GetFullPath(Path.Combine(steamApps, "common", name))));
        }

        return folders.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Alle GOG-Spiele werden als Kandidaten geliefert; die Prüfung auf SkyrimSE.exe sortiert den Rest aus.
    private static List<string> FindGogFolders()
    {
        var folders = new List<string>();
        using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var games = hive.OpenSubKey(@"SOFTWARE\GOG.com\Games");
        foreach (var id in games?.GetSubKeyNames() ?? [])
        {
            using var game = games!.OpenSubKey(id);
            if (game?.GetValue("path") is string { Length: > 0 } path)
            {
                folders.Add(path);
            }
        }

        return folders;
    }

    private static List<string> ReadValues(string file, string key)
    {
        try
        {
            return Regex.Matches(File.ReadAllText(file), $"\"{key}\"\\s+\"([^\"]+)\"")
                .Select(match => match.Groups[1].Value.Replace(@"\\", @"\"))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
