using System.Buffers.Binary;
using System.Text;

namespace NordCore.Core;

/// <summary>Liest einzelne Modelle und Bewegungen aus Archiven (BSA). Die Archive bleiben unverändert.</summary>
/// <param name="archives">Bei gleichen Dateien gilt das letzte.</param>
internal sealed class GameArchives(IEnumerable<string> archives)
{
    private static readonly string[] Names = ["Skyrim - Meshes0.bsa", "Skyrim - Meshes1.bsa", "Skyrim - Animations.bsa",
        .. Enumerable.Range(0, 9).Select(number => $"Skyrim - Textures{number}.bsa")];

    private const uint Version = 105;
    private const uint IsCompressed = 0x4, HasNames = 0x100, Toggled = 0x40000000;
    private const int LargestFile = 1 << 28;

    private sealed record Entry(string Archive, uint Flags, uint Size, uint Offset);

    private readonly Lazy<Dictionary<string, Entry>> _files = new(() =>
    {
        var files = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        foreach (var archive in archives)
        {
            ReadList(archive, files);
        }

        return files;
    });

    /// <summary>Skyrims eigene Archive.</summary>
    public GameArchives(string data)
        : this(Names.Select(name => Path.Combine(data, name)).Where(File.Exists))
    {
    }

    /// <summary>Alle Dateien in diesem Ordner und darunter.</summary>
    public IEnumerable<string> Under(string folder) => _files.Value.Keys.Select(path => path.Replace('\\', '/')).Where(path => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase));

    public bool Has(string path) => _files.Value.ContainsKey(path.Replace('/', '\\'));

    /// <param name="path">Unter Data, etwa „meshes/weapons/iron/longsword.nif“.</param>
    public byte[]? Read(string path)
    {
        if (!_files.Value.TryGetValue(path.Replace('/', '\\'), out var entry))
        {
            return null;
        }

        using var stream = File.OpenRead(entry.Archive);
        stream.Seek(entry.Offset, SeekOrigin.Begin);
        var content = new byte[entry.Size & (Toggled - 1)];
        stream.ReadExactly(content);
        var start = (entry.Flags & HasNames) != 0 ? 1 + content[0] : 0;
        if ((entry.Flags & IsCompressed) != 0 == ((entry.Size & Toggled) != 0))
        {
            return content[start..];
        }

        var size = BinaryPrimitives.ReadInt32LittleEndian(content.AsSpan(start));
        return size is >= 0 and <= LargestFile ? Lz4.Decode(content.AsSpan(start + 4), size) : throw Damaged(entry.Archive);
    }

    private static InvalidDataException Damaged(string archive) => new($"{Path.GetFileName(archive)} ist beschädigt. Lass die Spieldateien von Steam überprüfen.");

    private static void ReadList(string archive, Dictionary<string, Entry> files)
    {
        using var stream = File.OpenRead(archive);
        using var reader = new BinaryReader(stream, Encoding.Latin1);
        if (reader.ReadUInt32() != 0x00415342 || reader.ReadUInt32() != Version)
        {
            throw Damaged(archive);
        }

        reader.ReadUInt32();
        var flags = reader.ReadUInt32();
        var (folders, count) = (reader.ReadInt32(), reader.ReadInt32());
        reader.ReadUInt32();
        var names = reader.ReadInt32();
        reader.ReadUInt32();
        var counts = Enumerable.Range(0, folders).Select(_ =>
        {
            reader.ReadUInt64();
            var inFolder = reader.ReadInt32();
            reader.ReadBytes(12);
            return inFolder;
        }).ToList();
        var entries = new List<(string Folder, uint Size, uint Offset)>(count);
        foreach (var inFolder in counts)
        {
            var folder = Encoding.Latin1.GetString(reader.ReadBytes(reader.ReadByte())).TrimEnd('\0');
            for (var i = 0; i < inFolder; i++)
            {
                reader.ReadUInt64();
                entries.Add((folder, reader.ReadUInt32(), reader.ReadUInt32()));
            }
        }

        var list = Encoding.Latin1.GetString(reader.ReadBytes(names)).Split('\0');
        if (list.Length < entries.Count)
        {
            throw Damaged(archive);
        }

        foreach (var (index, (folder, size, offset)) in entries.Index())
        {
            files[$"{folder}\\{list[index]}"] = new Entry(archive, flags, size, offset);
        }
    }
}

/// <summary>Entpackt LZ4 im Rahmenformat, wie es Skyrims Archive enthalten.</summary>
internal static class Lz4
{
    public static byte[] Decode(ReadOnlySpan<byte> data, int size)
    {
        try
        {
            return DecodeFrame(data, size);
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException)
        {
            throw new InvalidDataException("Die Daten im Archiv sind beschädigt.", e);
        }
    }

    private static byte[] DecodeFrame(ReadOnlySpan<byte> data, int size)
    {
        const uint stored = 0x8000_0000;
        if (BinaryPrimitives.ReadUInt32LittleEndian(data) != 0x184D2204)
        {
            throw new ArgumentException("Kein LZ4.");
        }

        var flags = data[4];
        var offset = 7 + ((flags & 8) != 0 ? 8 : 0) + ((flags & 1) != 0 ? 4 : 0);
        var result = new byte[size];
        var written = 0;
        while (BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]) is var head and not 0)
        {
            var block = data.Slice(offset + 4, (int)(head & ~stored));
            offset += 4 + block.Length + ((flags & 16) != 0 ? 4 : 0);
            if ((head & stored) != 0)
            {
                block.CopyTo(result.AsSpan(written));
                written += block.Length;
            }
            else
            {
                written = DecodeBlock(block, result, written);
            }
        }

        return written == size ? result : throw new ArgumentException("Zu kurz.");
    }

    private static int DecodeBlock(ReadOnlySpan<byte> block, byte[] result, int written)
    {
        for (var i = 0; i < block.Length;)
        {
            var token = block[i++];
            var length = Length(block, ref i, token >> 4);
            block.Slice(i, length).CopyTo(result.AsSpan(written));
            i += length;
            written += length;
            if (i >= block.Length)
            {
                break;
            }

            var back = block[i] | (block[i + 1] << 8);
            i += 2;
            length = Length(block, ref i, token & 15) + 4;
            // Quelle und Ziel dürfen sich überlappen, deshalb Byte für Byte.
            for (var end = written + length; written < end; written++)
            {
                result[written] = result[written - back];
            }
        }

        return written;
    }

    private static int Length(ReadOnlySpan<byte> block, ref int i, int length)
    {
        if (length == 15)
        {
            byte more;
            do
            {
                more = block[i++];
                length = checked(length + more);
            }
            while (more == 255);
        }

        return length;
    }
}
