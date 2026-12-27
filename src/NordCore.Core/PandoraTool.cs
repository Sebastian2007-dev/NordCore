using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace NordCore.Core;

/// <summary>Ein Programm, das aus Animationsmods neue Verhaltensdateien für Skyrim erzeugt.</summary>
public interface IAnimationTool
{
    string Version { get; }

    bool IsInstalled { get; }

    /// <summary>Liest game\Data und schreibt das Ergebnis nach output. Beide Ordner gehören NordCore.</summary>
    void Run(string game, string output, CancellationToken cancel);
}

/// <summary>
/// Pandora Behaviour Engine (GPL-3.0). NordCore liefert es nicht mit, sondern lädt auf Wunsch genau diese
/// Ausgabe von GitHub und prüft sie. Es läuft unsichtbar auf einem eigenen Desktop.
/// </summary>
public sealed class PandoraTool : IAnimationTool
{
    public const string ProjectPage = "https://github.com/Monitor221hz/Pandora-Behaviour-Engine-Plus";
    public const int DownloadMegabytes = 80;

    private const string Release = "5.0.0-beta";
    private const string ProgramName = "Pandora Behaviour Engine+.exe";
    private const string DownloadUrl = $"{ProjectPage}/releases/download/v{Release}/Pandora_Behaviour_Engine_v{Release}_win-x64_net.zip";
    private const string DownloadHash = "89C57C0D2F27AFD038A68105ACFF9577CE49A34969EC2B0DB75D5354CFE17688";

    private readonly string _root;
    private readonly string _hash;
    private readonly Func<HttpMessageHandler> _network;

    public PandoraTool(string root)
        : this(root, DownloadHash, () => new SocketsHttpHandler())
    {
    }

    internal PandoraTool(string root, string hash, Func<HttpMessageHandler> network)
    {
        _root = root;
        _hash = hash;
        _network = network;
    }

    public string Version => Release;

    public bool IsInstalled => File.Exists(Program);

    private string Folder => Path.Combine(_root, Release);

    private string Program => Path.Combine(Folder, ProgramName);

    /// <exception cref="IOException">Der Download ist fehlgeschlagen.</exception>
    /// <exception cref="InvalidDataException">Die geladene Datei ist nicht die erwartete.</exception>
    public async Task Install(IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var work = Path.Combine(_root, $".work-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(work);
            var file = Path.Combine(work, "pandora.zip");
            await Download(file, progress, cancel);
            await using (var stream = File.OpenRead(file))
            {
                if (Convert.ToHexString(await SHA256.HashDataAsync(stream, cancel)) != _hash)
                {
                    throw new InvalidDataException("Die geladene Datei ist nicht das geprüfte Pandora und wurde verworfen.");
                }
            }

            var files = Path.Combine(work, "files");
            using (var archive = ModArchive.Open(file))
            {
                // Dateien zur Fehlersuche braucht nur, wer Pandora entwickelt.
                archive.Extract(archive.Files.Select(item => item.Path).Where(path => !path.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(path => path), files, null, cancel);
            }

            if (!File.Exists(Path.Combine(files, ProgramName)))
            {
                throw new InvalidDataException("In der geladenen Datei fehlt Pandora.");
            }

            ModLibrary.TryDelete(Folder);
            Directory.Move(files, Folder);
            Log.Write($"Pandora {Release} eingerichtet.");
        }
        finally
        {
            ModLibrary.TryDelete(work);
        }
    }

    private async Task Download(string file, IProgress<double>? progress, CancellationToken cancel)
    {
        using var client = new HttpClient(_network());
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NordCore");
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        try
        {
            using var response = await client.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancel);
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(cancel);
            await using var target = File.Create(file);
            var total = Math.Max(1, response.Content.Headers.ContentLength ?? (long)DownloadMegabytes << 20);
            var buffer = new byte[128 * 1024];
            long done = 0;
            while (true)
            {
                // Nur eine Minute ganz ohne Daten gilt als Abbruch, langsame Leitungen dürfen länger brauchen.
                idle.CancelAfter(TimeSpan.FromMinutes(1));
                var read = await source.ReadAsync(buffer, idle.Token);
                if (read == 0)
                {
                    return;
                }

                await target.WriteAsync(buffer.AsMemory(0, read), cancel);
                done += read;
                progress?.Report(Math.Min(1, (double)done / total));
            }
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !cancel.IsCancellationRequested)
        {
            Log.Write($"Pandora-Download fehlgeschlagen: {e}");
            throw new IOException("Pandora konnte nicht geladen werden. Prüfe deine Internetverbindung und versuche es noch einmal.", e);
        }
    }

    public void Run(string game, string output, CancellationToken cancel)
    {
        // Die Pfade stehen auch in Pandoras eigener Einstellungsdatei. Sonst übernähme es dort alte.
        File.WriteAllText(Path.Combine(Folder, "Settings.json"), new JsonObject
        {
            ["app"] = new JsonObject(),
            ["games"] = new JsonObject
            {
                ["SkyrimSE"] = new JsonObject { ["gameDataPath"] = Path.Combine(game, "Data"), ["outputPath"] = output },
            },
        }.ToJsonString());

        try
        {
            var code = HiddenProcess.Run(
                Program, ["--tesv", game, "--output", output, "--auto_run", "--auto_close"], Folder, TimeSpan.FromMinutes(5), cancel);
            if (code != 0)
            {
                throw new InvalidDataException($"Pandora hat mit einem Fehler abgebrochen ({code}).");
            }
        }
        catch (Exception e) when (e is Win32Exception or TimeoutException)
        {
            throw new InvalidDataException($"Pandora konnte die Animationen nicht einbauen: {e.Message}", e);
        }
    }
}
