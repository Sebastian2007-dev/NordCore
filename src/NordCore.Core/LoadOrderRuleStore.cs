namespace NordCore.Core;

/// <summary>
/// Holt die Regelliste des LOOT-Projekts von GitHub und bewahrt sie auf. Ohne Verbindung gilt der letzte Stand.
/// Der Zweig v0.29 behält sein Format, neue Formate bekommen dort einen eigenen Zweig.
/// </summary>
public sealed class LoadOrderRuleStore
{
    public const string ProjectPage = "https://loot.github.io/";

    private const int MaxSize = 20 * 1024 * 1024;
    private const string MasterlistUrl = "https://raw.githubusercontent.com/loot/skyrimse/v0.29/masterlist.yaml";
    private const string PreludeUrl = "https://raw.githubusercontent.com/loot/prelude/v0.29/prelude.yaml";

    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

    private readonly string _folder;
    private readonly Func<HttpMessageHandler> _network;
    private readonly Lock _lock = new();
    // Hauptfenster und Mods-Fenster haben eigene Objekte für denselben Ordner.
    private static readonly SemaphoreSlim Updating = new(1);
    private (DateTime Modified, LoadOrderRules? Rules) _loaded;

    public LoadOrderRuleStore(string folder)
        : this(folder, () => new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10) })
    {
    }

    internal LoadOrderRuleStore(string folder, Func<HttpMessageHandler> network)
    {
        _folder = folder;
        _network = network;
    }

    /// <summary>Stand der gespeicherten Regeln, null ohne Regeln.</summary>
    public DateTime? Updated => File.Exists(RulesFile) ? File.GetLastWriteTime(RulesFile) : null;

    public bool IsOutdated => Updated is not { } updated || DateTime.Now - updated > MaxAge || updated > DateTime.Now;

    // Beide Teile gehören zusammen und liegen deshalb in einer Datei.
    private string RulesFile => Path.Combine(_folder, "loot-skyrimse.json");

    private sealed record Saved(string Masterlist, string Prelude);

    /// <summary>Liefert null ohne brauchbare Regeln. Dann gilt die einfache Reihenfolge.</summary>
    internal LoadOrderRules? Load()
    {
        lock (_lock)
        {
            if (Updated is not { } updated)
            {
                return null;
            }

            if (_loaded.Modified != updated)
            {
                try
                {
                    var saved = JsonFile.Read<Saved>(RulesFile);
                    _loaded = (updated, saved is { Masterlist: not null, Prelude: not null } ? LoadOrderRules.Parse(saved.Masterlist, saved.Prelude) : null);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    Log.Write($"Regeln für die Ladereihenfolge nicht lesbar: {e.Message}");
                    _loaded = (updated, null);
                }
            }

            return _loaded.Rules;
        }
    }

    /// <summary>Aktualisiert veraltete Regeln. Ohne Verbindung geht es mit den alten weiter, spätestens nach dieser Zeit.</summary>
    public async Task Refresh(TimeSpan limit)
    {
        using var timeout = new CancellationTokenSource(limit);
        try
        {
            await Updating.WaitAsync(timeout.Token);
            try
            {
                if (IsOutdated)
                {
                    await Update(timeout.Token);
                }
            }
            finally
            {
                Updating.Release();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
        {
            Log.Write($"Regeln für die Ladereihenfolge nicht aktualisiert: {e.Message}");
        }
    }

    /// <summary>Lädt die neueste Liste. Schlägt das fehl, bleibt die alte.</summary>
    /// <exception cref="IOException">Keine Verbindung.</exception>
    /// <exception cref="InvalidDataException">Die geladene Liste ist unbrauchbar.</exception>
    public async Task Update(CancellationToken cancel = default)
    {
        using var client = new HttpClient(_network()) { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = MaxSize };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NordCore");
        string[] texts;
        try
        {
            texts = await Task.WhenAll(client.GetStringAsync(MasterlistUrl, cancel), client.GetStringAsync(PreludeUrl, cancel));
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !cancel.IsCancellationRequested)
        {
            throw new IOException("Die Regeln für die Ladereihenfolge konnten nicht geladen werden. Prüfe deine Internetverbindung.", e);
        }

        await Task.Run(() =>
        {
            LoadOrderRules.Parse(texts[0], texts[1]);
            JsonFile.Write(RulesFile, new Saved(texts[0], texts[1]));
        }, cancel);
        Log.Write("Regeln für die Ladereihenfolge aktualisiert.");
    }
}
