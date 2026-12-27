namespace NordCore.Core;

/// <summary>
/// Findet das Skyrim-Titelbild, das Steam lokal zwischenspeichert.
/// Das Bild gehört Bethesda und wird deshalb nur vom PC des Nutzers geladen, nie mitgeliefert.
/// </summary>
public static class SteamArtwork
{
    public static string? FindHero(string? steamRoot)
    {
        if (steamRoot is null)
        {
            return null;
        }

        var cache = Path.Combine(steamRoot, "appcache", "librarycache");
        var folder = Path.Combine(cache, GameScanner.SteamAppId);
        try
        {
            // Je nach Steam-Version direkt im Ordner, in einem Unterordner oder mit ID im Namen.
            var hero = Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, "library_hero.jpg", SearchOption.AllDirectories).FirstOrDefault()
                : null;
            var flat = Path.Combine(cache, $"{GameScanner.SteamAppId}_library_hero.jpg");
            return hero ?? (File.Exists(flat) ? flat : null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
