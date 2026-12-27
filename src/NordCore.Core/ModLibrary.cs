using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>Eine importierte Mod. Files sind Pfade unter Skyrims Data-Ordner.</summary>
public sealed record Mod(
    string Id, string Name, string? Version, string? Author, string ArchiveName, string ArchiveHash, DateTime Imported,
    List<string> Files, List<ModPlugin> Plugins, List<string> Skipped, List<string> Hints)
{
    [JsonIgnore]
    public bool IsSkse => Skse.IsSkse(Files);

    [JsonIgnore]
    public bool NeedsSkse => Skse.IsNeededBy(Files);
}

/// <summary>Ablage aller importierten Mods. Jede liegt unverändert in einem eigenen Ordner.</summary>
public sealed class ModLibrary
{
    private const string StagingPrefix = ".staging-";
    private const long SpaceReserve = 1L << 30;

    private readonly string _root;
    private readonly List<Mod> _mods = [];

    public ModLibrary(string root)
    {
        _root = root;
        Directory.CreateDirectory(root);
        foreach (var folder in Directory.GetDirectories(root))
        {
            var name = Path.GetFileName(folder);
            if (name.StartsWith(StagingPrefix, StringComparison.Ordinal))
            {
                TryDelete(folder);
            }
            else if (Regex.IsMatch(name, "^[0-9a-f]{8}$"))
            {
                Load(folder, name);
            }
        }
    }

    public IReadOnlyList<Mod> Mods => _mods;

    public string FileOf(Mod mod, string target) => Path.Combine(_root, mod.Id, "files", target);

    /// <summary>Entpackt eine geprüfte Mod in die Ablage. Bricht etwas ab, bleibt nichts zurück.</summary>
    public Mod Import(ModArchive archive, ModAnalysis analysis, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        if (analysis.Problem is { } problem)
        {
            throw new InvalidDataException(problem);
        }

        var hash = HashOf(archive.FullPath);
        if (_mods.Find(mod => mod.ArchiveHash == hash) is { } known)
        {
            throw new InvalidDataException($"Dieses Archiv ist schon importiert: {known.Name}");
        }

        var needed = analysis.Files.Sum(file => file.Size);
        var free = new DriveInfo(Path.GetFullPath(_root)).AvailableFreeSpace;
        if (needed > free - SpaceReserve)
        {
            throw new IOException($"Zu wenig Speicherplatz: Die Mod braucht {needed >> 20} MB, frei sind {free >> 20} MB.");
        }

        var id = Guid.NewGuid().ToString("N")[..8];
        var staging = Path.Combine(_root, StagingPrefix + id);
        try
        {
            var files = Path.Combine(staging, "files");
            Directory.CreateDirectory(files);
            archive.Extract(analysis.Files.ToDictionary(file => file.Source, file => file.Target), files, progress, cancel);
            var mod = new Mod(
                id, analysis.Name, analysis.Version, analysis.Author, Path.GetFileName(archive.FullPath), hash, DateTime.UtcNow,
                analysis.Files.Select(file => file.Target).ToList(),
                analysis.Plugins.Select(plugin => ModPlugin.Read(Path.Combine(files, plugin))).ToList(),
                analysis.Skipped.ToList(), analysis.Hints.ToList());
            JsonFile.Write(Path.Combine(staging, "mod.json"), mod);
            Directory.Move(staging, Path.Combine(_root, id));
            _mods.Add(mod);
            return mod;
        }
        catch
        {
            TryDelete(staging);
            throw;
        }
    }

    public void Remove(Mod mod)
    {
        // Erst umbenennen: So ist die Mod auch nach einem Abbruch entweder ganz da oder ganz weg.
        var trash = Path.Combine(_root, StagingPrefix + mod.Id);
        Directory.Move(Path.Combine(_root, mod.Id), trash);
        _mods.Remove(mod);
        TryDelete(trash);
    }

    private void Load(string folder, string id)
    {
        try
        {
            var mod = JsonFile.Read<Mod>(Path.Combine(folder, "mod.json"));
            if (mod is not { Name: not null, Files: not null, Plugins: not null, Skipped: not null, Hints: not null } || mod.Id != id)
            {
                throw new InvalidDataException($"Unvollständige Mod: {folder}");
            }

            mod.Files.ForEach(file => SafePath.Normalize(file));
            _mods.Add(mod);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write($"Mod nicht lesbar, sie wird ausgelassen: {e.Message}");
        }
    }

    private static string HashOf(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Aufräumen beim nächsten Start: {folder}: {e.Message}");
        }
    }
}
