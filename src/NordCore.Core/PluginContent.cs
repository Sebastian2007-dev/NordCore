using System.Buffers.Binary;

namespace NordCore.Core;

/// <summary>
/// Was ein Plugin im Spiel berührt: Overrides sind veränderte Einträge anderer Plugins, Assets die Dateien in den
/// Archiven, die Skyrim mit ihm lädt.
/// </summary>
internal sealed record PluginContent(IReadOnlySet<(string Master, uint Id)> Overrides, IReadOnlySet<(ulong Folder, ulong File)> Assets)
{
    private static readonly Dictionary<string, (string Key, PluginContent Content)> Known = new(StringComparer.OrdinalIgnoreCase);

    public static PluginContent Read(string file, ModPlugin plugin)
    {
        var archives = new[] { ".bsa", " - Textures.bsa" }.Select(end => Path.ChangeExtension(file, null) + end).Where(File.Exists).ToList();
        var key = string.Join('|', archives.Prepend(file).Select(path => new FileInfo(path)).Select(info => $"{info.Length}/{info.LastWriteTimeUtc.Ticks}"));
        lock (Known)
        {
            if (Known.TryGetValue(file, out var known) && known.Key == key)
            {
                return known.Content;
            }
        }

        var content = new PluginContent(ReadOverrides(file, plugin), archives.SelectMany(ReadArchive).ToHashSet());
        lock (Known)
        {
            Known[file] = (key, content);
        }

        return content;
    }

    // Gelesen werden nur die Köpfe der Einträge. Das erste Byte der Kennung nennt den Master.
    private static HashSet<(string, uint)> ReadOverrides(string file, ModPlugin plugin)
    {
        var result = new HashSet<(string, uint)>();
        var masters = plugin.Masters.Select(name => name.ToLowerInvariant()).ToList();
        using var stream = File.OpenRead(file);
        var header = new byte[24];
        while (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length)
        {
            if (header.AsSpan(0, 4).SequenceEqual("GRUP"u8))
            {
                continue;
            }

            var id = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12));
            if ((int)(id >> 24) < masters.Count && !header.AsSpan(0, 4).SequenceEqual("TES4"u8))
            {
                result.Add((masters[(int)(id >> 24)], id & 0xFFFFFF));
            }

            stream.Seek(BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4)), SeekOrigin.Current);
        }

        return result;
    }

    // Archive nennen Ordner und Dateien als Prüfsummen, das genügt zum Vergleichen.
    private static List<(ulong, ulong)> ReadArchive(string file)
    {
        var result = new List<(ulong, ulong)>();
        using var reader = new BinaryReader(File.OpenRead(file));
        if (reader.BaseStream.Length < 36 || reader.ReadUInt32() != 0x00415342)
        {
            return result;
        }

        var version = reader.ReadUInt32();
        if (version is not (104 or 105))
        {
            return result;
        }

        var start = reader.ReadUInt32();
        var hasNames = (reader.ReadUInt32() & 1) != 0;
        var folders = new (ulong Hash, uint Count)[Math.Min(reader.ReadUInt32(), 1_000_000)];
        reader.BaseStream.Position = start;
        try
        {
            for (var i = 0; i < folders.Length; i++)
            {
                folders[i] = (reader.ReadUInt64(), reader.ReadUInt32());
                reader.ReadBytes(version == 105 ? 12 : 4);
            }

            foreach (var (folder, count) in folders)
            {
                if (hasNames)
                {
                    reader.ReadBytes(reader.ReadByte());
                }

                for (var i = 0; i < count; i++)
                {
                    result.Add((folder, reader.ReadUInt64()));
                    reader.ReadUInt64();
                }
            }
        }
        catch (EndOfStreamException)
        {
            Log.Write($"Archiv ist unvollständig: {file}");
        }

        return result;
    }
}
