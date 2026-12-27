using System.Buffers.Binary;
using System.Text;

namespace NordCore.Core;

/// <summary>Kopfdaten eines Skyrim-Plugins. Masters sind die Plugins, ohne die Skyrim beim Start abstürzt.</summary>
public sealed record ModPlugin(string Name, bool IsMaster, List<string> Masters)
{
    // Skyrim benutzt für Pluginnamen Windows-1252, nicht UTF-8.
    internal static readonly Encoding Encoding = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    /// <exception cref="InvalidDataException">Die Datei ist kein Skyrim-Plugin.</exception>
    public static ModPlugin Read(string file)
    {
        var name = Path.GetFileName(file);
        using var stream = File.OpenRead(file);
        var header = new byte[24];
        if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length
            || !header.AsSpan(0, 4).SequenceEqual("TES4"u8))
        {
            throw new InvalidDataException($"{name} ist kein gültiges Skyrim-Plugin.");
        }

        var size = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4));
        if (size > stream.Length - header.Length || size > 64 * 1024 * 1024)
        {
            throw new InvalidDataException($"{name} ist beschädigt.");
        }

        var data = new byte[size];
        stream.ReadExactly(data);
        var masters = new List<string>();
        for (var offset = 0; offset + 6 <= data.Length;)
        {
            var length = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + 4));
            if (offset + 6 + length > data.Length)
            {
                break;
            }

            if (data.AsSpan(offset, 4).SequenceEqual("MAST"u8))
            {
                masters.Add(Encoding.GetString(data, offset + 6, length).TrimEnd('\0'));
            }

            offset += 6 + length;
        }

        var masterFlag = (BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8)) & 1) != 0;
        return new ModPlugin(name, masterFlag || Path.GetExtension(name).ToLowerInvariant() is ".esm" or ".esl", masters);
    }
}
