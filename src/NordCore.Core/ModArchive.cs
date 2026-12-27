using SharpCompress.Archives;
using SharpCompress.Common;

namespace NordCore.Core;

public sealed record ArchiveFile(string Path, long Size);

/// <summary>Ein ZIP-, 7z- oder RAR-Archiv, dessen Dateipfade bereits geprüft sind.</summary>
public sealed class ModArchive : IDisposable
{
    private readonly IArchive _archive;
    private readonly Dictionary<string, IArchiveEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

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

    public byte[] Read(string path) => Guard(() =>
    {
        using var content = new MemoryStream();
        using var source = _entries[path].OpenEntryStream();
        CopyChecked(source, content, _entries[path], default);
        return content.ToArray();
    });

    /// <summary>Entpackt nur die genannten Dateien. Schlüssel: Pfad im Archiv, Wert: Pfad unter folder.</summary>
    public void Extract(
        IReadOnlyDictionary<string, string> targets, string folder,
        IProgress<double>? progress = null, CancellationToken cancel = default) => Guard(() =>
    {
        var total = Math.Max(1, targets.Keys.Sum(path => _entries[path].Size));
        var open = new HashSet<string>(targets.Keys, StringComparer.OrdinalIgnoreCase);
        long done = 0;

        void Write(string path, IEntry entry, Func<Stream> openSource)
        {
            var target = Path.Combine(folder, SafePath.Normalize(targets[path]));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using (var source = openSource())
            using (var file = new FileStream(target, FileMode.CreateNew))
            {
                CopyChecked(source, file, entry, cancel);
            }

            open.Remove(path);
            done += entry.Size;
            progress?.Report((double)done / total);
        }

        if (_archive.IsSolid || _archive.Type == ArchiveType.SevenZip)
        {
            // Hier hängen die Dateien voneinander ab, einzeln gelesen würde alles mehrfach entpackt.
            using var reader = _archive.ExtractAllEntries();
            while (open.Count > 0 && reader.MoveToNextEntry())
            {
                cancel.ThrowIfCancellationRequested();
                if (!reader.Entry.IsDirectory && SafePath.Normalize(reader.Entry.Key ?? "") is var path && open.Contains(path))
                {
                    Write(path, reader.Entry, reader.OpenEntryStream);
                }
            }
        }
        else
        {
            foreach (var path in targets.Keys)
            {
                Write(path, _entries[path], _entries[path].OpenEntryStream);
            }
        }

        return open.Count == 0
            ? true
            : throw new InvalidDataException($"Das Archiv ist beschädigt, es fehlt: {open.First()}");
    });

    public void Dispose() => _archive.Dispose();

    // Die Größe aus dem Inhaltsverzeichnis gilt als Obergrenze, sonst könnte ein Archiv die Platte füllen.
    private static void CopyChecked(Stream source, Stream target, IEntry entry, CancellationToken cancel)
    {
        var buffer = new byte[128 * 1024];
        var crc = uint.MaxValue;
        long written = 0;
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            cancel.ThrowIfCancellationRequested();
            written += read;
            if (written > entry.Size)
            {
                break;
            }

            crc = Crc32.Append(crc, buffer.AsSpan(0, read));
            target.Write(buffer, 0, read);
        }

        // Manche Archive enthalten keine Prüfsumme, sie erscheint dann als 0.
        if (written != entry.Size || (entry.Crc != 0 && (uint)entry.Crc != ~crc))
        {
            throw new InvalidDataException($"Das Archiv ist beschädigt: {entry.Key}");
        }
    }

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
