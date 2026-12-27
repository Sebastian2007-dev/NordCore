using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>Eine importierte Mod. Files sind Pfade unter Skyrims Data-Ordner.</summary>
public sealed record Mod(
    string Id, string Name, string? Version, string? Author, string ArchiveName, string ArchiveHash, DateTime Imported,
    List<string> Files, List<ModPlugin> Plugins, List<string> Skipped, List<string> Hints, List<string>? Choices = null)
{
    [JsonIgnore]
    public bool IsSkse => Skse.IsSkse(Files);

    [JsonIgnore]
    public bool NeedsSkse => Skse.IsNeededBy(Files);
}

/// <summary>Ein vollständig entpacktes Archiv, aus dem noch ausgewählt wird. Dispose räumt es weg.</summary>
public sealed class UnpackedMod(string folder, string archiveName, string archiveHash) : IDisposable
{
    public string Folder { get; } = folder;

    internal string ArchiveName { get; } = archiveName;

    internal string ArchiveHash { get; } = archiveHash;

    public void Dispose() => ModLibrary.TryDelete(Folder);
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
                // Nur alte Reste, denn ein zweites NordCore könnte gerade importieren.
                if (Directory.GetCreationTimeUtc(folder) < DateTime.UtcNow.AddDays(-1))
                {
                    TryDelete(folder);
                }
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

        var hash = RequireNew(archive);
        RequireSpace(analysis.Files.Sum(file => file.Size));
        return Store(analysis, Path.GetFileName(archive.FullPath), hash, folder => archive.Extract(
            analysis.Files.ToDictionary(file => file.Source, file => file.Target), folder, progress, cancel));
    }

    /// <summary>
    /// Entpackt ein Archiv mit Auswahl-Installer vollständig. Bei zusammenhängend gepackten Archiven liegen
    /// Fragen und Bilder oft ganz hinten, einzeln gelesen würde alles doppelt entpackt.
    /// </summary>
    public UnpackedMod Unpack(ModArchive archive, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var hash = RequireNew(archive);
        RequireSpace(archive.Files.Sum(file => file.Size));
        var unpacked = new UnpackedMod(Path.Combine(_root, $"{StagingPrefix}{Guid.NewGuid():N}"), Path.GetFileName(archive.FullPath), hash);
        try
        {
            Directory.CreateDirectory(unpacked.Folder);
            archive.Extract(archive.Files.ToDictionary(file => file.Path, file => file.Path), unpacked.Folder, progress, cancel);
            return unpacked;
        }
        catch
        {
            unpacked.Dispose();
            throw;
        }
    }

    /// <summary>Übernimmt die ausgewählten Dateien aus einem entpackten Archiv.</summary>
    public Mod Import(UnpackedMod unpacked, ModAnalysis resolved) =>
        Store(resolved, unpacked.ArchiveName, unpacked.ArchiveHash, folder =>
        {
            foreach (var group in resolved.Files.GroupBy(file => file.Source, StringComparer.OrdinalIgnoreCase))
            {
                // Eine Quelle kann mehrere Ziele haben. Kopieren statt verschieben, damit nach einem Fehler nichts fehlt.
                foreach (var file in group)
                {
                    var target = Path.Combine(folder, SafePath.Normalize(file.Target));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(Path.Combine(unpacked.Folder, file.Source), target);
                }
            }
        });

    private string RequireNew(ModArchive archive)
    {
        var hash = HashOf(archive.FullPath);
        return _mods.Find(mod => mod.ArchiveHash == hash) is { } known
            ? throw new InvalidDataException($"Dieses Archiv ist schon importiert: {known.Name}")
            : hash;
    }

    private void RequireSpace(long needed)
    {
        var free = new DriveInfo(Path.GetFullPath(_root)).AvailableFreeSpace;
        if (needed > free - SpaceReserve)
        {
            throw new IOException($"Zu wenig Speicherplatz: Die Mod braucht {needed >> 20} MB, frei sind {free >> 20} MB.");
        }
    }

    private Mod Store(ModAnalysis analysis, string archiveName, string hash, Action<string> fill)
    {
        var id = Guid.NewGuid().ToString("N")[..8];
        var staging = Path.Combine(_root, StagingPrefix + id);
        try
        {
            var files = Path.Combine(staging, "files");
            Directory.CreateDirectory(files);
            fill(files);
            var mod = new Mod(
                id, analysis.Name, analysis.Version, analysis.Author, archiveName, hash, DateTime.UtcNow,
                analysis.Files.Select(file => file.Target).ToList(),
                analysis.Plugins.Select(plugin => ModPlugin.Read(Path.Combine(files, plugin))).ToList(),
                analysis.Skipped.ToList(), analysis.Hints.ToList(), analysis.Choices?.ToList());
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

    internal static void TryDelete(string folder)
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
