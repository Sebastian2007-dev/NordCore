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
        var (flags, fields) = ReadHeader(file);
        var name = Path.GetFileName(file);
        return new ModPlugin(
            name, (flags & 1) != 0 || Path.GetExtension(name).ToLowerInvariant() is ".esm" or ".esl",
            fields.Where(field => field.Type == "MAST").Select(field => field.Text).ToList());
    }

    /// <summary>Der Beschreibungstext des Autors, oft mit der Version.</summary>
    internal static string? ReadDescription(string file) => ReadHeader(file).Fields.FirstOrDefault(field => field.Type == "SNAM").Text;

    private static (uint Flags, List<(string Type, string Text)> Fields) ReadHeader(string file)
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
        var fields = new List<(string, string)>();
        for (var offset = 0; offset + 6 <= data.Length;)
        {
            var length = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + 4));
            if (offset + 6 + length > data.Length)
            {
                break;
            }

            var type = Encoding.GetString(data, offset, 4);
            if (type is "MAST" or "SNAM")
            {
                fields.Add((type, Encoding.GetString(data, offset + 6, length).TrimEnd('\0')));
            }

            offset += 6 + length;
        }

        return (BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8)), fields);
    }
}
