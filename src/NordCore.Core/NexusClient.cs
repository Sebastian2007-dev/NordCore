using System.Net;
using System.Text.Json;

namespace NordCore.Core;

public sealed record NexusUser(string Name, bool IsPremium);

public enum NexusCategory
{
    Main = 1,
    Patch = 2,
    Optional = 3,
    Old = 4,
    Misc = 5,
    Deleted = 6,
    Archived = 7,
}

public sealed record NexusFile(int Id, string Name, string? Version, NexusCategory Category, string FileName, long? Size, DateTime UploadedUtc);

/// <summary>Alle Dateien einer Mod. Updates nennt zu einer alten Datei die neue.</summary>
public sealed record NexusFiles(IReadOnlyList<NexusFile> Files, IReadOnlyDictionary<int, int> Updates)
{
    /// <summary>
    /// Die neuere Fassung einer Datei oder null. Verlässlich ist nur die Verkettung durch den Autor. Fehlt sie,
    /// zählt eine einzige neuere Hauptdatei, falls die eigene inzwischen als alt gilt.
    /// </summary>
    public NexusFile? UpdateFor(NexusFile current)
    {
        var id = current.Id;
        var seen = new HashSet<int> { id };
        while (Updates.TryGetValue(id, out var next))
        {
            // Ein Kreis nennt keine neueste Datei.
            id = seen.Add(next) ? next : current.Id;
            if (id == current.Id)
            {
                break;
            }
        }

        if (id != current.Id && Files.FirstOrDefault(file => file.Id == id) is { } newest && IsCurrent(newest))
        {
            return newest;
        }

        var main = Files.Where(file => file.Category == NexusCategory.Main && file.UploadedUtc > current.UploadedUtc).ToList();
        return !IsCurrent(current) && main.Count == 1 ? main[0] : null;
    }

    public NexusFile? Find(NexusSource source) => source.FileId is { } id
        ? Files.FirstOrDefault(file => file.Id == id)
        : Files.Where(file => source.UploadedUtc is { } time && Math.Abs((file.UploadedUtc - time).TotalSeconds) <= 60)
            .MinBy(file => Math.Abs((file.UploadedUtc - source.UploadedUtc!.Value).TotalSeconds));

    private static bool IsCurrent(NexusFile file) => file.Category is not (NexusCategory.Old or NexusCategory.Deleted or NexusCategory.Archived);
}

/// <summary>Fragt die offizielle Schnittstelle von Nexus Mods ab, immer mit dem Schlüssel des Nutzers.</summary>
public sealed class NexusClient : IDisposable
{
    public const string Game = "skyrimspecialedition";

    private const string Address = "https://api.nexusmods.com/v1/";
    private const int MaxSize = 20 * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly Func<string?> _key;

    /// <param name="key">Liefert den aktuellen Schlüssel oder null ohne Anmeldung.</param>
    public NexusClient(Func<string?> key)
        : this(key, new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10) })
    {
    }

    internal NexusClient(Func<string?> key, HttpMessageHandler network)
    {
        _key = key;
        _http = new HttpClient(network) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = MaxSize };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"{AppInfo.Name}/{AppInfo.Version}");
    }

    public void Dispose() => _http.Dispose();

    /// <summary>Prüft einen Schlüssel.</summary>
    /// <exception cref="IOException">Keine Verbindung oder abgelehnt, die Meldung nennt den Grund.</exception>
    public async Task<NexusUser> Validate(string? key = null, CancellationToken cancel = default)
    {
        var user = await Get("users/validate.json", cancel, key);
        return new NexusUser(Text(user, "name") ?? "Unbekannt", user.TryGetProperty("is_premium", out var premium) && premium.ValueKind == JsonValueKind.True);
    }

    public async Task<NexusFile> File(int modId, int fileId, CancellationToken cancel = default) =>
        ReadFile(await Get($"games/{Game}/mods/{modId}/files/{fileId}.json", cancel));

    public async Task<NexusFiles> Files(int modId, CancellationToken cancel = default)
    {
        var data = await Get($"games/{Game}/mods/{modId}/files.json", cancel);
        var updates = new Dictionary<int, int>();
        foreach (var update in Items(data, "file_updates"))
        {
            if (Number(update, "old_file_id") is { } old && Number(update, "new_file_id") is { } next)
            {
                updates[(int)old] = (int)next;
            }
        }

        return new NexusFiles(Items(data, "files").Select(ReadFile).ToList(), updates);
    }

    /// <summary>Liefert die Adresse der Datei. Ohne Premium geht das nur mit einem frischen Link von der Webseite.</summary>
    public async Task<Uri> DownloadAddress(NexusLink link, CancellationToken cancel = default)
    {
        var query = link is { Key: { } key, Expires: { } expires } ? $"?key={Uri.EscapeDataString(key)}&expires={expires}" : "";
        var data = await Get($"games/{Game}/mods/{link.ModId}/files/{link.FileId}/download_link.json{query}", cancel);
        return data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0
            && Uri.TryCreate(Text(data[0], "URI"), UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps
            ? address : throw new IOException("Nexus hat keinen Download-Server genannt. Versuche es später noch einmal.");
    }

    private async Task<JsonElement> Get(string path, CancellationToken cancel, string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Address + path);
        request.Headers.Add("apikey", key ?? _key() ?? throw new IOException("Du bist nicht bei Nexus angemeldet. Das geht unter „Optionen“."));
        request.Headers.Add("Application-Name", AppInfo.Name);
        request.Headers.Add("Application-Version", AppInfo.Version);
        try
        {
            using var response = await _http.SendAsync(request, cancel);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new FileNotFoundException("Diese Datei gibt es bei Nexus nicht mehr.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new IOException(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => "Nexus kennt deinen Schlüssel nicht. Trage ihn unter „Optionen“ neu ein.",
                    HttpStatusCode.Forbidden => "Nexus erlaubt das nicht. Ohne Premium musst du den Download auf der Nexus-Seite starten.",
                    HttpStatusCode.BadRequest or HttpStatusCode.Gone => "Der Download-Link ist abgelaufen. Klicke auf der Nexus-Seite noch einmal auf den Download.",
                    HttpStatusCode.TooManyRequests => "Nexus nimmt gerade keine weiteren Anfragen an. Versuche es in einer Stunde noch einmal.",
                    _ => $"Nexus antwortet mit Fehler {(int)response.StatusCode}. Versuche es später noch einmal.",
                });
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancel));
            return document.RootElement.Clone();
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            throw new IOException("Nexus ist gerade nicht erreichbar. Prüfe deine Internetverbindung.", e);
        }
    }

    private static NexusFile ReadFile(JsonElement file) => new(
        (int)(Number(file, "file_id") ?? 0), Text(file, "name") ?? "", Text(file, "version"), (NexusCategory)(Number(file, "category_id") ?? 0),
        Text(file, "file_name") ?? "", Number(file, "size_in_bytes") ?? Number(file, "size_kb") * 1024, DateTimeOffset.FromUnixTimeSeconds(Math.Clamp(Number(file, "uploaded_timestamp") ?? 0, 0, 253402300799)).UtcDateTime);

    private static IEnumerable<JsonElement> Items(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var items) && items.ValueKind == JsonValueKind.Array ? items.EnumerateArray() : [];

    private static string? Text(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? Number(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;
}
