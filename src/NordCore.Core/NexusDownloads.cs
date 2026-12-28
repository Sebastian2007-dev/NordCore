namespace NordCore.Core;

public enum DownloadState
{
    Waiting,
    Loading,
    Done,
    Failed,
}

/// <summary>Ein Download von Nexus. File ist erst gesetzt, wenn er fertig ist.</summary>
public sealed record NexusDownload(int ModId, int FileId, string Name, string? Version, DownloadState State, double Progress = 0, string? File = null, string? Problem = null);

/// <summary>Lädt Dateien von Nexus nacheinander in den Download-Ordner und merkt sich, woher sie stammen.</summary>
public sealed class NexusDownloads
{
    private const long SpaceReserve = 1L << 30;
    private const string PartType = ".nordcore-part";

    private readonly NexusClient _client;
    private readonly HttpClient _http;
    private readonly string _folder;
    private readonly string _file;
    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _turn = new(1);
    private readonly List<NexusDownload> _items;
    private readonly Dictionary<int, CancellationTokenSource> _running = [];
    private readonly Dictionary<string, NexusSource> _sources;

    private sealed record Saved(List<NexusDownload> Items, Dictionary<string, NexusSource> Sources);

    /// <param name="folder">Hier landen die Archive.</param>
    /// <param name="file">Hier merkt sich NordCore Liste und Herkunft.</param>
    public NexusDownloads(NexusClient client, string folder, string file)
        : this(client, folder, file, new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15) })
    {
    }

    internal NexusDownloads(NexusClient client, string folder, string file, HttpMessageHandler network)
    {
        _client = client;
        _folder = folder;
        _file = file;
        // Große Mods dauern länger als jede feste Frist, abgebrochen wird nur bei Stillstand.
        _http = new HttpClient(network) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"{AppInfo.Name}/{AppInfo.Version}");
        Saved? saved = null;
        try
        {
            saved = JsonFile.Read<Saved>(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write($"Download-Liste nicht lesbar: {e.Message}");
        }

        _sources = saved?.Sources ?? [];
        RemoveParts();
        // Angefangenes lässt sich nach einem Neustart nicht fortsetzen, die Links gelten nur kurz.
        _items = (saved?.Items ?? []).Where(item => item is { Name: not null, File: not null, State: DownloadState.Done } && File.Exists(item.File)).ToList();
    }

    /// <summary>Kommt auch von Hintergrund-Threads.</summary>
    public event Action? Changed;

    public IReadOnlyList<NexusDownload> Items
    {
        get
        {
            lock (_lock)
            {
                return _items.ToList();
            }
        }
    }

    /// <summary>Herkunft eines Archivs, aus der eigenen Liste oder aus dem Dateinamen.</summary>
    public NexusSource? SourceOf(Mod mod)
    {
        lock (_lock)
        {
            return _sources.GetValueOrDefault(mod.ArchiveHash) ?? NexusSource.FromFileName(mod.ArchiveName);
        }
    }

    /// <summary>Beginnt einen Download. Läuft er schon oder ist er fertig, passiert nichts.</summary>
    public Task Add(NexusLink link)
    {
        var cancel = new CancellationTokenSource();
        lock (_lock)
        {
            var known = _items.Find(item => item.FileId == link.FileId);
            if (known is { State: DownloadState.Waiting or DownloadState.Loading } || (known is { State: DownloadState.Done } && File.Exists(known.File)))
            {
                return Task.CompletedTask;
            }

            _items.RemoveAll(item => item.FileId == link.FileId);
            _items.Insert(0, new NexusDownload(link.ModId, link.FileId, $"Nexus-Mod {link.ModId}", null, DownloadState.Waiting));
            _running[link.FileId] = cancel;
        }

        Changed?.Invoke();
        return Task.Run(() => Run(link, cancel));
    }

    /// <summary>Bricht den Download ab oder nimmt ihn aus der Liste. Ein fertiges Archiv bleibt im Download-Ordner.</summary>
    public void Remove(NexusDownload download)
    {
        lock (_lock)
        {
            if (_running.TryGetValue(download.FileId, out var cancel))
            {
                cancel.Cancel();
            }

            _items.RemoveAll(item => item.FileId == download.FileId);
            Save();
        }

        Changed?.Invoke();
    }

    public bool IsBusy => Items.Any(item => item.State is DownloadState.Waiting or DownloadState.Loading);

    /// <summary>Bricht alles Laufende ab, etwa beim Beenden.</summary>
    public void CancelAll()
    {
        lock (_lock)
        {
            foreach (var cancel in _running.Values)
            {
                cancel.Cancel();
            }
        }
    }

    // Reste eines Absturzes. NordCore läuft nur einmal, deshalb gehören sie zu keinem laufenden Download.
    private void RemoveParts()
    {
        try
        {
            foreach (var part in Directory.Exists(_folder) ? Directory.GetFiles(_folder, "*" + PartType) : [])
            {
                TryDelete(part);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Download-Ordner nicht lesbar: {e.Message}");
        }
    }

    private async Task Run(NexusLink link, CancellationTokenSource cancel)
    {
        try
        {
            // Name und Adresse sofort holen: Der Link gilt nur kurz, die Warteschlange kann lang sein.
            var file = await _client.File(link.ModId, link.FileId, cancel.Token);
            Update(link, item => item with { Name = file.Name.Length > 0 ? file.Name : file.FileName, Version = file.Version });
            var address = await _client.DownloadAddress(link, cancel.Token);
            var name = NameOf(file, address);
            var part = Path.Combine(_folder, $"{name}.{link.FileId}{PartType}");
            await _turn.WaitAsync(cancel.Token);
            try
            {
                Update(link, item => item with { State = DownloadState.Loading });
                Directory.CreateDirectory(_folder);
                await Load(address, part, file.Size, link, cancel);
                var target = Unused(name);
                File.Move(part, target);
                var hash = ModLibrary.HashOf(target);
                lock (_lock)
                {
                    _sources[hash] = new NexusSource(link.ModId, link.FileId, file.UploadedUtc);
                }

                Update(link, item => item with { State = DownloadState.Done, Progress = 1, File = target }, save: true);
                Log.Write($"Von Nexus geladen: {Path.GetFileName(target)}");
            }
            finally
            {
                TryDelete(part);
                _turn.Release();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException or OperationCanceledException)
        {
            Log.Write($"Nexus-Download {link.ModId}/{link.FileId} beendet: {e.Message}");
            // Selbst abgebrochen: Unter derselben Kennung kann schon ein neuer Versuch laufen.
            if (!cancel.IsCancellationRequested)
            {
                Update(link, item => item with
                {
                    State = DownloadState.Failed,
                    Problem = e is IOException or UnauthorizedAccessException ? e.Message : "Die Verbindung wurde unterbrochen.",
                });
            }
        }
        finally
        {
            lock (_lock)
            {
                if (_running.GetValueOrDefault(link.FileId) == cancel)
                {
                    _running.Remove(link.FileId);
                }
            }
        }
    }

    private async Task Load(Uri address, string part, long? expected, NexusLink link, CancellationTokenSource cancel)
    {
        using var stalled = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
        stalled.CancelAfter(TimeSpan.FromSeconds(60));
        using var response = await _http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, stalled.Token);
        if (!response.IsSuccessStatusCode)
        {
            throw new IOException($"Der Download-Server antwortet mit Fehler {(int)response.StatusCode}. Starte den Download auf der Nexus-Seite neu.");
        }

        var size = response.Content.Headers.ContentLength ?? expected;
        if (size > new DriveInfo(Path.GetFullPath(_folder)).AvailableFreeSpace - SpaceReserve)
        {
            throw new IOException($"Zu wenig Speicherplatz: Der Download braucht {size >> 20} MB.");
        }

        await using var source = await response.Content.ReadAsStreamAsync(stalled.Token);
        await using var target = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None);
        var buffer = new byte[1 << 17];
        long done = 0;
        var shown = 0.0;
        while (await source.ReadAsync(buffer, stalled.Token) is var count and > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, count), stalled.Token);
            stalled.CancelAfter(TimeSpan.FromSeconds(60));
            done += count;
            if (size > 0 && (double)done / size.Value is var progress && progress - shown >= 0.01)
            {
                shown = progress;
                Update(link, item => item with { Progress = Math.Min(progress, 1) });
            }
        }

        if (response.Content.Headers.ContentLength is { } length && done != length)
        {
            throw new IOException("Der Download ist unvollständig. Starte ihn auf der Nexus-Seite neu.");
        }
    }

    private void Update(NexusLink link, Func<NexusDownload, NexusDownload> change, bool save = false)
    {
        lock (_lock)
        {
            // Fehlt er, hat ihn der Nutzer inzwischen entfernt.
            if (_items.FindIndex(item => item.FileId == link.FileId) is var index and >= 0)
            {
                _items[index] = change(_items[index]);
            }

            if (save)
            {
                Save();
            }
        }

        Changed?.Invoke();
    }

    private void Save()
    {
        try
        {
            JsonFile.Write(_file, new Saved(_items.Where(item => item.State == DownloadState.Done).ToList(), _sources));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Download-Liste nicht gespeichert: {e.Message}");
        }
    }

    // Der Name kommt aus dem Netz und darf nicht aus dem Ordner herausführen.
    private static string NameOf(NexusFile file, Uri address)
    {
        var name = new[] { file.FileName, Uri.UnescapeDataString(address.Segments[^1]) }
            .Select(text => string.Concat(text.Split('/', '\\')[^1].Split(Path.GetInvalidFileNameChars())).Trim(' ', '.'))
            .FirstOrDefault(text => Path.GetExtension(text).ToLowerInvariant() is ".zip" or ".7z" or ".rar" or SkMod.Extension);
        return name is null ? throw new IOException("Diese Datei ist kein Mod-Archiv (ZIP, 7z oder RAR).")
            : name.Length > 150 ? name[..140] + Path.GetExtension(name) : name;
    }

    private string Unused(string name)
    {
        var path = Path.Combine(_folder, name);
        for (var i = 1; File.Exists(path); i++)
        {
            path = Path.Combine(_folder, $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");
        }

        return path;
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Rest eines Downloads bleibt liegen: {e.Message}");
        }
    }
}
