namespace NordCore.Core;

/// <summary>Eine neuere Fassung zu einer importierten Mod.</summary>
public sealed record NexusUpdate(int ModId, int FileId, string Name, string? Version);

/// <summary>Sucht auf Knopfdruck nach neueren Fassungen und merkt sich das Ergebnis.</summary>
public sealed class NexusUpdates(NexusClient client, NexusDownloads downloads, string file)
{
    private Saved? _saved;

    // Der Schlüssel enthält die Neuinstallationen, nach einem Update verschwindet der Hinweis von selbst.
    private sealed record Saved(DateTime Checked, Dictionary<string, NexusUpdate> Updates);

    private Saved? State
    {
        get
        {
            try
            {
                return _saved ??= JsonFile.Read<Saved>(file) is { Updates: not null } saved ? saved : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Log.Write($"Update-Liste nicht lesbar: {e.Message}");
                return null;
            }
        }
    }

    public DateTime? Checked => State?.Checked;

    public NexusUpdate? For(Mod mod) => State?.Updates.GetValueOrDefault(mod.DeployId);

    /// <returns>Anzahl der Updates und der Mods, deren Herkunft unbekannt ist.</returns>
    /// <exception cref="IOException">Nexus ist nicht erreichbar oder lehnt ab. Das bisherige Ergebnis bleibt.</exception>
    public async Task<(int Found, int Unknown)> Check(IReadOnlyList<Mod> mods, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var found = new Dictionary<string, NexusUpdate>();
        var pages = mods.Select(mod => (Mod: mod, Source: downloads.SourceOf(mod))).ToLookup(item => item.Source?.ModId);
        var unknown = pages[null].Count();
        foreach (var (index, page) in pages.Where(page => page.Key is not null).Index())
        {
            NexusFiles? files = null;
            try
            {
                files = await client.Files(page.Key!.Value, cancel);
            }
            catch (FileNotFoundException)
            {
                Log.Write($"Nexus-Mod {page.Key} gibt es nicht mehr.");
            }

            foreach (var (mod, source) in page)
            {
                if (files?.Find(source!) is not { } current)
                {
                    unknown++;
                }
                else if (files.UpdateFor(current) is { } update)
                {
                    found[mod.DeployId] = new NexusUpdate(page.Key!.Value, update.Id, update.Name, update.Version);
                }
            }

            progress?.Report((index + 1.0) / pages.Count(page => page.Key is not null));
        }

        _saved = new Saved(DateTime.Now, found);
        JsonFile.Write(file, _saved);
        Log.Write($"Nach Updates gesucht: {found.Count} gefunden, {unknown} unbekannt");
        return (found.Count, unknown);
    }
}
