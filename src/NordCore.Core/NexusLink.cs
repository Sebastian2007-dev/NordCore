using System.Globalization;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>Ein Klick auf „Mod Manager Download“ bei Nexus. Key und Expires erlauben den Download auch ohne Premium.</summary>
public sealed record NexusLink(int ModId, int FileId, string? Key, long? Expires)
{
    /// <exception cref="InvalidDataException">Der Link ist unbrauchbar oder gehört zu etwas anderem.</exception>
    public static NexusLink Parse(string text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != "nxm")
        {
            throw new InvalidDataException("Das ist kein Download-Link von Nexus.");
        }

        if (!uri.Host.Equals(NexusClient.Game, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Dieser Download ist für ein anderes Spiel ({uri.Host}). NordCore unterstützt nur Skyrim Special Edition.");
        }

        if (uri.AbsolutePath.StartsWith("/collections/", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Nexus-Sammlungen kann NordCore noch nicht laden, nur einzelne Mods.");
        }

        var path = Regex.Match(uri.AbsolutePath, @"^/mods/(\d{1,9})/files/(\d{1,9})/?$");
        if (!path.Success)
        {
            throw new InvalidDataException("Diesen Nexus-Link versteht NordCore nicht.");
        }

        var values = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(part => part.Split('=', 2))
            .Where(part => part.Length == 2).GroupBy(part => part[0]).ToDictionary(part => part.Key, part => Uri.UnescapeDataString(part.First()[1]));
        return new NexusLink(
            int.Parse(path.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(path.Groups[2].Value, CultureInfo.InvariantCulture),
            values.GetValueOrDefault("key"), long.TryParse(values.GetValueOrDefault("expires"), CultureInfo.InvariantCulture, out var expires) ? expires : null);
    }

    /// <summary>Seite, auf der man genau diese Datei über den Mod-Manager lädt.</summary>
    public static string PageOf(int modId, int? fileId = null) =>
        $"https://www.nexusmods.com/{NexusClient.Game}/mods/{modId}?tab=files{(fileId is null ? "" : $"&file_id={fileId}&nmm=1")}";
}

/// <summary>Herkunft eines Archivs. FileId ist unbekannt, wenn es aus dem Browser stammt.</summary>
public sealed record NexusSource(int ModId, int? FileId, DateTime? UploadedUtc)
{
    /// <summary>
    /// Nexus schreibt die Herkunft in den Dateinamen: früher "Name-ModId-Version-Zeitstempel",
    /// inzwischen "Name ModId Version Zeitpunkt Kennung".
    /// </summary>
    public static NexusSource? FromFileName(string file)
    {
        var name = Regex.Replace(Path.GetFileNameWithoutExtension(file), @"\s*\(\d+\)$", "");
        if (Regex.Match(name, @"^.+?-(?<mod>\d{1,9})-[\w.-]+-(?<time>\d{10})$") is { Success: true } old)
        {
            return new NexusSource(IdOf(old), null, DateTimeOffset.FromUnixTimeSeconds(long.Parse(old.Groups["time"].Value, CultureInfo.InvariantCulture)).UtcDateTime);
        }

        return Regex.Match(name, @"^.+ (?<mod>\d{1,9}) \S+ (?<time>\d{4}-\d\d-\d\dT\d\d-\d\dZ) \w+$") is { Success: true } current
            && DateTime.TryParseExact(current.Groups["time"].Value, "yyyy-MM-dd'T'HH-mm'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time)
            ? new NexusSource(IdOf(current), null, time) : null;
    }

    private static int IdOf(Match match) => int.Parse(match.Groups["mod"].Value, CultureInfo.InvariantCulture);
}
