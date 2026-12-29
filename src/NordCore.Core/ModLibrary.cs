using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>
/// Eine importierte Mod. Files sind Pfade unter Skyrims Data-Ordner. ArchivePath ist der Ort des Archivs beim
/// Import, es kann inzwischen fehlen. Revision zählt die Neuinstallationen.
/// </summary>
public sealed record Mod(
    string Id, string Name, string? Version, string? Author, string ArchiveName, string ArchiveHash, DateTime Imported,
    List<string> Files, List<ModPlugin> Plugins, List<string> Skipped, List<string> Hints, List<string>? Choices = null,
    string? ArchivePath = null, int Revision = 0, SkModInfo? Package = null, LegacyReport? Legacy = null)
{
    // Nach einer Neuinstallation sind alle Dateien neu einzusetzen, auch wenn sie gleich heißen.
    [JsonIgnore]
    internal string DeployId => Revision == 0 ? Id : $"{Id}-{Revision}";

    /// <summary>Enthält Modelle, die erst BodySlide baut.</summary>
    [JsonIgnore]
    public bool HasBodyTemplates => BodyCatalog.HasTemplates(Files);

    [JsonIgnore]
    public bool HasAnimations => Files.Any(BehaviorBuilder.IsPart);

    /// <summary>Bringt Körperformen und Vorlagen mit und ist damit die Grundlage für andere Körper-Mods.</summary>
    [JsonIgnore]
    public bool IsBodyBase => HasBodyTemplates && BodyCatalog.HasPresets(Files);

    [JsonIgnore]
    public bool IsEnb => !IsRenderer && Enb.IsEnb(Files);

    /// <summary>Eine .skmod mit eigenem Renderer.</summary>
    [JsonIgnore]
    public bool IsRenderer => Package is not null && Renderer.IsRenderer(Files);

    /// <summary>Kein Inhalt für Skyrim, sondern ein Programm, das andere Mods erst möglich macht.</summary>
    [JsonIgnore]
    public bool IsTool => IsSkse || IsEnb || IsAddressLibrary;

    [JsonIgnore]
    public bool IsAddressLibrary => AddressLibrary.IsAddressLibrary(Files);

    [JsonIgnore]
    public bool IsEnbPreset => Enb.IsPreset(Files);

    [JsonIgnore]
    public bool IsSkse => Skse.IsSkse(Files);

    [JsonIgnore]
    public bool NeedsSkse => Skse.IsNeededBy(Files) || Package?.NeedsSkse == true;
}

/// <summary>Ein vollständig entpacktes Archiv, aus dem noch ausgewählt wird. Dispose räumt es weg.</summary>
public sealed class UnpackedMod(string folder, string archivePath, string archiveHash) : IDisposable
{
    public string Folder { get; } = folder;

    internal string ArchivePath { get; } = archivePath;

    internal string ArchiveHash { get; } = archiveHash;

    public void Dispose() => ModLibrary.TryDelete(Folder);
}

/// <summary>Ablage aller importierten Mods. Jede liegt in einem eigenen Ordner, Dateien für das alte Skyrim umgewandelt.</summary>
public sealed class ModLibrary
{
    private const string StagingPrefix = ".staging-";
    private const string OldPrefix = ".old-";
    private const long SpaceReserve = 1L << 30;

    private readonly string _root;
    private readonly List<Mod> _mods = [];

    public ModLibrary(string root)
    {
        _root = root;
        Directory.CreateDirectory(root);
        RecoverReplaced();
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

    /// <summary>Skyrims Data-Ordner. Aus ihm stammen die Vorlagen für eigene Gegenstände.</summary>
    internal string? GameData { get; set; }

    /// <summary>Zählt jede Änderung, damit andere ihre Zwischenstände verwerfen können.</summary>
    internal int Changes { get; private set; }

    public string FileOf(Mod mod, string target) => Path.Combine(_root, mod.Id, "files", target);

    /// <summary>Entpackt eine geprüfte Mod in die Ablage. Bricht etwas ab, bleibt nichts zurück.</summary>
    /// <param name="replaced">Diese Mod wird ersetzt und behält ihre Kennung.</param>
    /// <param name="apply">Setzt die ersetzte Mod ein. Schlägt das fehl, bleibt die bisherige.</param>
    public Mod Import(
        ModArchive archive, ModAnalysis analysis, IProgress<ImportProgress>? progress = null, CancellationToken cancel = default,
        Mod? replaced = null, Action? apply = null)
    {
        if (analysis.Problem is { } problem)
        {
            throw new InvalidDataException(problem);
        }

        RequireSpace(analysis.Files.Sum(file => file.Size));
        return Store(analysis, archive.FullPath, replaced, apply, progress, cancel, folder => WhileHashing(archive, replaced, cancel, stop => archive.Extract(
            analysis.Files.ToDictionary(file => file.Source, file => file.Target), folder, progress, stop)));
    }

    /// <summary>
    /// Entpackt ein Archiv mit Auswahl-Installer vollständig. Bei zusammenhängend gepackten Archiven liegen
    /// Fragen und Bilder oft ganz hinten, einzeln gelesen würde alles doppelt entpackt.
    /// </summary>
    public UnpackedMod Unpack(ModArchive archive, IProgress<ImportProgress>? progress = null, CancellationToken cancel = default, Mod? replaced = null)
    {
        RequireSpace(archive.Files.Sum(file => file.Size));
        var folder = Path.Combine(_root, $"{StagingPrefix}{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(folder);
            var hash = WhileHashing(archive, replaced, cancel, stop =>
                archive.Extract(archive.Files.ToDictionary(file => file.Path, file => file.Path), folder, progress, stop));
            return new UnpackedMod(folder, archive.FullPath, hash);
        }
        catch
        {
            TryDelete(folder);
            throw;
        }
    }

    /// <summary>Übernimmt die ausgewählten Dateien aus einem entpackten Archiv.</summary>
    public Mod Import(UnpackedMod unpacked, ModAnalysis resolved, Mod? replaced = null, Action? apply = null,
        IProgress<ImportProgress>? progress = null, CancellationToken cancel = default) =>
        Store(resolved, unpacked.ArchivePath, replaced, apply, progress, cancel, folder =>
        {
            foreach (var group in resolved.Files.GroupBy(file => file.Source, StringComparer.OrdinalIgnoreCase))
            {
                // Eine Quelle kann mehrere Ziele haben. Verlinken statt verschieben, damit nach einem Fehler nichts fehlt.
                foreach (var file in group)
                {
                    var target = Path.Combine(folder, SafePath.Normalize(file.Target));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    ModDeployer.LinkOrCopy(Path.Combine(unpacked.Folder, SafePath.Normalize(file.Source)), target);
                }
            }

            return unpacked.ArchiveHash;
        });

    // Die Prüfsumme eines großen Archivs dauert, deshalb entsteht sie neben dem Entpacken. Ist die Mod schon da, endet beides.
    private string WhileHashing(ModArchive archive, Mod? replaced, CancellationToken cancel, Action<CancellationToken> extract)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var hash = Task.Run(() =>
        {
            try
            {
                return RequireNew(archive, replaced, stop.Token);
            }
            catch
            {
                stop.Cancel();
                throw;
            }
        });
        try
        {
            extract(stop.Token);
        }
        catch (Exception e)
        {
            stop.Cancel();
            try
            {
                hash.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                // Dann zählt der Fehler beim Entpacken.
            }

            ExceptionDispatchInfo.Throw(e);
        }

        return hash.GetAwaiter().GetResult();
    }

    private string RequireNew(ModArchive archive, Mod? replaced, CancellationToken cancel)
    {
        var hash = HashOf(archive.FullPath, cancel);
        return _mods.Find(mod => mod.ArchiveHash == hash && mod.Id != replaced?.Id) is { } known
            ? throw new InvalidDataException($"Dieses Archiv ist schon importiert: {known.Name}. Du kannst sie dort neu installieren.")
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

    // fill füllt den Ordner und liefert die Prüfsumme des Archivs.
    private Mod Store(
        ModAnalysis analysis, string archive, Mod? replaced, Action? apply,
        IProgress<ImportProgress>? progress, CancellationToken cancel, Func<string, string> fill)
    {
        var id = replaced?.Id ?? Guid.NewGuid().ToString("N")[..8];
        var staging = Path.Combine(_root, $"{StagingPrefix}{Guid.NewGuid():N}");
        try
        {
            var files = Path.Combine(staging, "files");
            Directory.CreateDirectory(files);
            var hash = fill(files);
            var targets = analysis.Files.Select(file => file.Target).ToList();
            if (analysis.Package is { } package)
            {
                targets = targets.Select(target => ConvertImage(files, target, targets)).ToList();
                targets.AddRange(BuildItems(files, package.Id));
                targets.AddRange(BuildAnimations(files, package.Id));
            }

            var legacy = LegacyContent.Convert(files, targets, progress, cancel);
            progress?.Report(new ImportProgress(ImportStep.Finish, 1, 1, analysis.Files.Count, analysis.Files.Count, ""));
            var mod = new Mod(
                id, analysis.Name, analysis.Version, analysis.Author, Path.GetFileName(archive), hash, replaced?.Imported ?? DateTime.UtcNow,
                targets,
                targets.Where(ModAnalysis.IsPlugin).Select(plugin => ModPlugin.Read(Path.Combine(files, plugin))).ToList(),
                analysis.Skipped.ToList(), analysis.Hints.ToList(), analysis.Choices?.ToList(),
                Path.GetFullPath(archive), replaced is null ? 0 : replaced.Revision + 1, analysis.Package, legacy);
            JsonFile.Write(Path.Combine(staging, "mod.json"), mod);
            if (replaced is null)
            {
                Directory.Move(staging, Path.Combine(_root, id));
                _mods.Add(mod);
                Changes++;
            }
            else
            {
                Replace(replaced, mod, staging, apply, progress);
            }

            return mod;
        }
        catch
        {
            TryDelete(staging);
            throw;
        }
    }

    // Skyrim liest nur DDS. In einer .skmod dürfen die Texturen auch als PNG oder JPG liegen.
    private static string ConvertImage(string files, string target, List<string> all)
    {
        var texture = Path.ChangeExtension(target, ".dds");
        if (!target.StartsWith("textures/", StringComparison.OrdinalIgnoreCase) || !ImageTexture.IsImage(target) || all.Contains(texture, StringComparer.OrdinalIgnoreCase))
        {
            return target;
        }

        var file = Path.Combine(files, target);
        try
        {
            File.WriteAllBytes(Path.Combine(files, texture), ImageTexture.ToDds(File.ReadAllBytes(file)));
        }
        catch (InvalidDataException e)
        {
            throw new InvalidDataException($"data/{target}: {e.Message}", e);
        }

        File.Delete(file);
        return texture;
    }

    private IEnumerable<string> BuildItems(string files, string package)
    {
        byte[]? Content(string target) => Path.Combine(files, SafePath.Normalize(target)) is var file && File.Exists(file) ? File.ReadAllBytes(file) : null;
        var (items, worlds) = (Content(SkMod.ItemsOf(package)), Content(SkMod.WorldsOf(package)));
        if (items is not null || worlds is not null)
        {
            var game = new GameRecords(Path.Combine(GameData ?? "", GameRecords.FileName));
            var looks = new ItemLooks(package, files, game, new GameArchives(GameData ?? ""));
            File.WriteAllBytes(Path.Combine(files, CustomItems.PluginOf(package)), CustomItems.Build(items, game, looks, worlds));
            yield return CustomItems.PluginOf(package);
            foreach (var (file, content) in looks.Files)
            {
                var target = Path.Combine(files, SafePath.Normalize(file));
                if (File.Exists(target))
                {
                    throw new InvalidDataException($"data/{file}: Diese Datei baut NordCore selbst. Nimm sie aus der Mod heraus.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, content);
                yield return file;
            }
        }
    }

    private IEnumerable<string> BuildAnimations(string files, string package)
    {
        var source = Path.Combine(files, SafePath.Normalize(SkMod.AnimationsOf(package)));
        if (File.Exists(source))
        {
            byte[]? Asset(string name) => SafePath.Normalize($"{SkMod.AssetsOf(package)}/{name}") is var path && File.Exists(Path.Combine(files, path)) ? File.ReadAllBytes(Path.Combine(files, path)) : null;
            foreach (var (file, content) in CustomAnimations.Build(File.ReadAllBytes(source), package, Asset, new GameArchives(GameData ?? "")))
            {
                var target = Path.Combine(files, SafePath.Normalize(file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, content);
                yield return file;
            }
        }
    }

    private void Replace(Mod old, Mod mod, string staging, Action? apply, IProgress<ImportProgress>? progress)
    {
        var folder = Path.Combine(_root, mod.Id);
        var kept = Path.Combine(_root, OldPrefix + mod.Id);
        var index = _mods.FindIndex(known => known.Id == mod.Id);
        Directory.Move(folder, kept);
        try
        {
            Directory.Move(staging, folder);
            _mods[index] = mod;
            Changes++;
            apply?.Invoke();
        }
        catch
        {
            _mods[index] = old;
            Changes++;
            if (Directory.Exists(folder))
            {
                Directory.Move(folder, staging);
            }

            Directory.Move(kept, folder);
            throw;
        }

        progress?.Report(new ImportProgress(ImportStep.Clean, 1, 1, old.Files.Count, old.Files.Count, ""));
        TryDelete(kept);
    }

    // Nach einem Absturz beim Ersetzen: Fehlt die neue Mod, gilt wieder die alte, sonst ist sie überflüssig.
    private void RecoverReplaced()
    {
        foreach (var kept in Directory.GetDirectories(_root, OldPrefix + "*"))
        {
            var folder = Path.Combine(_root, Path.GetFileName(kept)[OldPrefix.Length..]);
            if (Directory.Exists(folder))
            {
                TryDelete(kept);
            }
            else
            {
                Directory.Move(kept, folder);
            }
        }
    }

    public void Remove(Mod mod)
    {
        // Erst umbenennen: So ist die Mod auch nach einem Abbruch entweder ganz da oder ganz weg.
        var trash = Path.Combine(_root, StagingPrefix + mod.Id);
        Directory.Move(Path.Combine(_root, mod.Id), trash);
        _mods.Remove(mod);
        Changes++;
        TryDelete(trash);
    }

    private void Load(string folder, string id)
    {
        try
        {
            var mod = JsonFile.Read<Mod>(Path.Combine(folder, "mod.json"));
            if (mod is not { Name: not null, Files: not null, Plugins: not null, Skipped: not null, Hints: not null, Package: null or { Id: not null, Needs: not null }, Legacy: null or { Open: not null } } || mod.Id != id)
            {
                throw new InvalidDataException($"Unvollständige Mod: {folder}");
            }

            mod.Files.ForEach(file => SafePath.Normalize(file));
            // Stammt aus der Zeit, bevor NordCore Pandora kannte.
            mod.Hints.RemoveAll(hint => hint.EndsWith("wenn NordCore Pandora einbindet.", StringComparison.Ordinal));
            _mods.Add(mod);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write($"Mod nicht lesbar, sie wird ausgelassen: {e.Message}");
        }
    }

    internal static string HashOf(string file, CancellationToken cancel = default)
    {
        using var stream = File.OpenRead(file);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 20];
        for (int read; (read = stream.Read(buffer)) > 0;)
        {
            cancel.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, read);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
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
