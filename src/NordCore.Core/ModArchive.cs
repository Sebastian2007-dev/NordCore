using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Hashing;
using System.Runtime.ExceptionServices;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace NordCore.Core;

public sealed record ArchiveFile(string Path, long Size);

/// <summary>Ein ZIP-, 7z- oder RAR-Archiv, dessen Dateipfade bereits geprüft sind.</summary>
public sealed class ModArchive : IDisposable
{
    private const int BufferedSize = 8 << 20;
    private const long ParallelFrom = 32 << 20;
    private const long QuickSize = 500L << 20;

    private readonly IArchive _archive;
    private readonly OrderedDictionary<string, IArchiveEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    // Große Mod-Archive überschreiten die Vorgaben der Bibliothek. Ein Gigabyte reicht für übliche 7z- und RAR-Archive.
    static ModArchive()
    {
        const long limit = 1L << 30;
        DictionarySizeLimits.Lzma = limit;
        DictionarySizeLimits.Lzma2 = limit;
        DictionarySizeLimits.Rar4 = limit;
        DictionarySizeLimits.Rar5 = limit;
        DictionarySizeLimits.Ppmd = limit;
        DictionarySizeLimits.ZStandard = limit;
    }

    private ModArchive(string file, IArchive archive)
    {
        FullPath = file;
        _archive = archive;
    }

    public string FullPath { get; }

    public IReadOnlyList<ArchiveFile> Files { get; private set; } = [];

    /// <exception cref="InvalidDataException">Das Archiv ist beschädigt, verschlüsselt oder unsicher.</exception>
    public static ModArchive Open(string file) => Guard(() =>
    {
        var result = new ModArchive(file, ArchiveFactory.OpenArchive(file));
        try
        {
            result.ReadEntries();
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    });

    private void ReadEntries()
    {
        var entries = _archive.Entries.ToList();
        if (_archive.IsEncrypted || entries.Any(entry => entry.IsEncrypted))
        {
            throw new InvalidDataException("Das Archiv ist mit einem Passwort geschützt.");
        }

        if (!_archive.IsComplete)
        {
            throw new InvalidDataException("Das Archiv ist unvollständig, es fehlen weitere Teile.");
        }

        foreach (var entry in entries.Where(entry => !entry.IsDirectory))
        {
            if (!string.IsNullOrEmpty(entry.LinkTarget))
            {
                throw new InvalidDataException($"Das Archiv enthält eine Verknüpfung, das ist nicht erlaubt: {entry.Key}");
            }

            if (!_entries.TryAdd(SafePath.Normalize(entry.Key ?? ""), entry))
            {
                throw new InvalidDataException($"Das Archiv enthält eine Datei doppelt: {entry.Key}");
            }
        }

        Files = _entries.Select(pair => new ArchiveFile(pair.Key, pair.Value.Size)).ToList();
    }

    /// <summary>Ob sich einzelne Dateien ohne langes Warten lesen lassen. Sonst muss dafür womöglich das ganze Archiv entpackt werden.</summary>
    internal bool IsQuickToRead => !(_archive.IsSolid || _archive.Type == ArchiveType.SevenZip) || Files.Sum(file => file.Size) <= QuickSize;

    public byte[] Read(string path) => Guard(() =>
    {
        using var content = new MemoryStream();
        using var source = _entries[path].OpenEntryStream();
        CopyChecked(source, content, _entries[path], null, default);
        return content.ToArray();
    });

    /// <summary>Entpackt nur die genannten Dateien. Schlüssel: Pfad im Archiv, Wert: Pfad unter folder.</summary>
    public void Extract(
        IReadOnlyDictionary<string, string> targets, string folder,
        IProgress<ImportProgress>? progress = null, CancellationToken cancel = default) => Guard(() =>
    {
        var total = targets.Keys.Sum(path => _entries[path].Size);
        if (_archive.Type == ArchiveType.SevenZip && ExtractWithSevenZip(targets, folder, total, progress, cancel))
        {
            return true;
        }

        var work = new Extraction(targets, folder, total, progress, cancel);
        if (_archive.IsSolid || _archive.Type == ArchiveType.SevenZip)
        {
            // Hier hängen die Dateien voneinander ab, einzeln gelesen würde alles mehrfach entpackt.
            var open = new HashSet<string>(targets.Keys, StringComparer.OrdinalIgnoreCase);
            using var reader = _archive.ExtractAllEntries();
            while (open.Count > 0 && reader.MoveToNextEntry())
            {
                cancel.ThrowIfCancellationRequested();
                if (!reader.Entry.IsDirectory && SafePath.Normalize(reader.Entry.Key ?? "") is var path && open.Remove(path))
                {
                    using var source = reader.OpenEntryStream();
                    work.Write(path, reader.Entry, source);
                }
            }

            return open.Count == 0
                ? true
                : throw new InvalidDataException($"Das Archiv ist beschädigt, es fehlt: {open.First()}");
        }

        // Jede Datei steht für sich. Ein Archiv liest aber immer nur eine Stelle, deshalb öffnet es jeder Kern selbst.
        Workers.Run(targets.Keys, total < ParallelFrom ? 1 : Workers.Count, cancel, () => Open(FullPath), (path, archive) =>
        {
            var entry = archive._entries[path];
            using var source = entry.OpenEntryStream();
            work.Write(path, entry, source);
        });
        return true;
    });

    // 7-Zip liefert nur den Inhalt der Dateien. Pfade, Größen und Prüfsummen behandelt weiterhin NordCore.
    // Ergibt false, wenn 7-Zip fehlt oder das Archiv nicht kennt. Dann ist nichts zurückgeblieben.
    private bool ExtractWithSevenZip(
        IReadOnlyDictionary<string, string> targets, string folder, long total, IProgress<ImportProgress>? progress, CancellationToken cancel)
    {
        if (!SevenZip.IsAvailable)
        {
            return false;
        }

        // Teile eines Archivs hängen nicht voneinander ab, deshalb kann jeden Teil ein eigener Vorgang entpacken.
        var groups = total < ParallelFrom ? [_entries.Keys.ToList()] : GroupsOf(targets);
        var count = Math.Clamp(groups.Count, 1, Math.Max(1, Workers.Count / 2));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        using var slots = new SemaphoreSlim(Workers.Count);
        var work = new Extraction(targets, folder, total, progress, stop.Token);
        Exception? failed = null;
        try
        {
            Workers.Run(groups, count, stop.Token, group =>
            {
                try
                {
                    ReadGroup(group, group.Count == _entries.Count, Math.Max(1, Workers.Count / count), work, slots);
                }
                catch (Exception e)
                {
                    Interlocked.CompareExchange(ref failed, e, null);
                    stop.Cancel();
                }
            });
        }
        catch (OperationCanceledException) when (failed is not null)
        {
            // Dann zählt der ursprüngliche Fehler.
        }

        cancel.ThrowIfCancellationRequested();
        if (failed is SevenZipException)
        {
            Log.Write($"7-Zip kann das Archiv nicht lesen, NordCore entpackt langsamer selbst: {Path.GetFileName(FullPath)}");
            work.Reset();
            return false;
        }

        if (failed is not null)
        {
            ExceptionDispatchInfo.Throw(failed);
        }

        return true;
    }

    // Jeder Block eines 7z-Archivs lässt sich einzeln entpacken. Viele kleine werden zusammengefasst, unnötige ausgelassen.
    private List<List<string>> GroupsOf(IReadOnlyDictionary<string, string> targets)
    {
        var blocks = SevenZip.BlocksOf(FullPath);
        var wanted = targets.Keys.Where(blocks.ContainsKey).Select(path => blocks[path]).ToHashSet();
        var parts = _entries.Where(pair => pair.Value.Size > 0 && blocks.TryGetValue(pair.Key, out var block) && wanted.Contains(block))
            .GroupBy(pair => blocks[pair.Key]).ToList();
        // Leere Dateien gehören zu keinem Block. Fehlt sonst eine Datei, ist die Liste nicht verlässlich.
        if (targets.Keys.Any(path => _entries[path].Size > 0 && !blocks.ContainsKey(path)))
        {
            return [_entries.Keys.ToList()];
        }

        var least = parts.Sum(part => part.Sum(pair => pair.Value.Size)) / (Workers.Count * 2);
        var groups = new List<(long Size, List<string> Files)>();
        foreach (var part in parts)
        {
            if (groups.Count == 0 || groups[^1].Size >= least)
            {
                groups.Add((0, []));
            }

            groups[^1].Files.AddRange(part.Select(pair => pair.Key));
            groups[^1] = (groups[^1].Size + part.Sum(pair => pair.Value.Size), groups[^1].Files);
        }

        var result = groups.OrderByDescending(group => group.Size).Select(group => group.Files).ToList();
        var empty = targets.Keys.Where(path => _entries[path].Size == 0).ToList();
        if (empty.Count > 0)
        {
            result.Add(empty);
        }

        return result;
    }

    // Alle Dateien einer Gruppe kommen hintereinander an, in der Reihenfolge des Archivs.
    private void ReadGroup(List<string> group, bool all, int threads, Extraction work, SemaphoreSlim slots)
    {
        using var output = group.All(path => _entries[path].Size == 0) ? null : SevenZip.Open(FullPath, all ? null : group, threads);
        using var stop = work.Cancel.Register(() => output?.Stop());
        var stream = output?.Stream ?? Stream.Null;
        Exception? failed = null;
        var writers = new List<Task>();
        var started = false;
        try
        {
            foreach (var path in group)
            {
                if (failed is not null)
                {
                    break;
                }

                var entry = _entries[path];
                if (!work.Targets.ContainsKey(path))
                {
                    CopyChecked(stream, Stream.Null, entry, _ => started = true, work.Cancel, shared: true);
                }
                else if (entry.Size > BufferedSize)
                {
                    work.Write(path, entry, stream, shared: true);
                    started = true;
                }
                else
                {
                    // Kleine Dateien schreiben mehrere Kerne, denn das Anlegen dauert länger als das Entpacken.
                    var buffer = ArrayPool<byte>.Shared.Rent((int)entry.Size);
                    var read = stream.ReadAtLeast(buffer.AsSpan(0, (int)entry.Size), (int)entry.Size, throwOnEndOfStream: false);
                    started |= read > 0;
                    if (read < entry.Size)
                    {
                        ArrayPool<byte>.Shared.Return(buffer);
                        throw Damaged(entry);
                    }

                    slots.Wait(work.Cancel);
                    writers.Add(Task.Run(() =>
                    {
                        try
                        {
                            using var source = new MemoryStream(buffer, 0, read);
                            work.Write(path, entry, source);
                        }
                        catch (Exception e)
                        {
                            Interlocked.CompareExchange(ref failed, e, null);
                        }
                        finally
                        {
                            ArrayPool<byte>.Shared.Return(buffer);
                            slots.Release();
                        }
                    }));
                }
            }
        }
        catch (InvalidDataException) when (work.Cancel.IsCancellationRequested)
        {
            throw new OperationCanceledException(work.Cancel);
        }
        catch (InvalidDataException e) when (!started)
        {
            throw new SevenZipException(e);
        }
        finally
        {
            // Erst wenn niemand mehr schreibt, darf der Aufrufer aufräumen.
            Task.WaitAll(writers);
        }

        if (failed is not null)
        {
            ExceptionDispatchInfo.Throw(failed);
        }
    }

    /// <summary>7-Zip liefert zu einem Teil des Archivs gar nichts.</summary>
    private sealed class SevenZipException(Exception inner) : Exception(inner.Message, inner);

    private sealed class Extraction(
        IReadOnlyDictionary<string, string> targets, string folder, long total, IProgress<ImportProgress>? progress, CancellationToken cancel)
    {
        private long _done;
        private int _files;
        private readonly ConcurrentBag<string> _written = [];

        public IReadOnlyDictionary<string, string> Targets { get; } = new Dictionary<string, string>(targets, StringComparer.OrdinalIgnoreCase);

        public CancellationToken Cancel => cancel;

        public void Write(string path, IEntry entry, Stream source, bool shared = false)
        {
            var target = Path.Combine(folder, SafePath.Normalize(Targets[path]));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using (var file = new FileStream(target, FileMode.CreateNew))
            {
                _written.Add(target);
                CopyChecked(source, file, entry, read => Report(Interlocked.Add(ref _done, read), _files, path), cancel, shared);
            }

            Report(Interlocked.Read(ref _done), Interlocked.Increment(ref _files), path);
        }

        // Nimmt alles zurück, damit ein zweiter Versuch die Dateien neu anlegen kann.
        public void Reset()
        {
            while (_written.TryTake(out var file))
            {
                File.Delete(file);
            }

            (_done, _files) = (0, 0);
        }

        private void Report(long done, int files, string path) =>
            progress?.Report(new ImportProgress(ImportStep.Extract, done, total, files, targets.Count, path));
    }

    public void Dispose() => _archive.Dispose();

    // Die Größe aus dem Inhaltsverzeichnis gilt als Obergrenze, sonst könnte ein Archiv die Platte füllen.
    // shared: Hinter dieser Datei folgt im selben Strom schon die nächste.
    private static void CopyChecked(Stream source, Stream target, IEntry entry, Action<int>? copied, CancellationToken cancel, bool shared = false)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            var crc = new Crc32();
            var open = entry.Size;
            int read;
            while (open > 0 && (read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, open))) > 0)
            {
                cancel.ThrowIfCancellationRequested();
                open -= read;
                crc.Append(buffer.AsSpan(0, read));
                target.Write(buffer, 0, read);
                copied?.Invoke(read);
            }

            // Manche Archive enthalten keine Prüfsumme, sie erscheint dann als 0.
            if (open > 0 || (!shared && source.Read(buffer, 0, 1) > 0) || (entry.Crc != 0 && (uint)entry.Crc != crc.GetCurrentHashAsUInt32()))
            {
                throw Damaged(entry);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static InvalidDataException Damaged(IEntry entry) => new($"Das Archiv ist beschädigt: {entry.Key}");

    // SharpCompress meldet kaputte Archive je nach Format mit sehr verschiedenen Ausnahmen.
    private static T Guard<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception e) when (e is not (IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException))
        {
            Log.Write($"Archivfehler: {e}");
            throw new InvalidDataException("Die Datei ist kein lesbares ZIP-, 7z- oder RAR-Archiv.", e);
        }
    }
}
