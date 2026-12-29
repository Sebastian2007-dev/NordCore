using System.Text;

namespace NordCore.Core;

internal sealed class NifBlock(string type, byte[] data)
{
    public string Type { get; set; } = type;

    public byte[] Data { get; set; } = data;
}

/// <summary>Eine Modelldatei (NIF), zerlegt in ihre Blöcke. Verweise zwischen Blöcken sind Nummern in Blocks.</summary>
internal sealed class NifFile
{
    /// <summary>Kennt das Format der Special Edition. Das alte Skyrim hat 83.</summary>
    public const uint SpecialStream = 100;

    private const string HeaderLine = "Gamebryo File Format, Version 20.2.0.7\n";

    private byte[] _version = [];
    private List<byte[]> _export = [];
    private List<uint> _groups = [];
    private byte[] _footer = [];

    public uint Stream { get; set; }

    public List<NifBlock> Blocks { get; private set; } = [];

    public List<string> Strings { get; private set; } = [];

    /// <summary>Der oberste Block, an dem alles hängt.</summary>
    public int Root => BitConverter.ToInt32(_footer) > 0 ? BitConverter.ToInt32(_footer, 4) : -1;

    /// <summary>Ein neues Modell. Der erste Block, den man anfügt, ist der oberste.</summary>
    public static NifFile Create(uint stream, params string[] strings) => new()
    {
        // Version 20.2.0.7, kleinstes Byte zuerst, Nutzerversion 12.
        _version = [7, 0, 2, 20, 1, 12, 0, 0, 0],
        _export = [[0], [0], [0]],
        _footer = [1, 0, 0, 0, 0, 0, 0, 0],
        Stream = stream,
        Strings = [.. strings],
    };

    /// <summary>Die Fassung von Bethesda oder 0, wenn es kein Modell ist.</summary>
    public static uint StreamOf(ReadOnlySpan<byte> file)
    {
        // Kopfzeile, Version, Byte-Folge, Nutzerversion, Anzahl der Blöcke.
        var stream = HeaderLine.Length + 13;
        return file.Length > stream + 4 && file.StartsWith(Encoding.ASCII.GetBytes(HeaderLine)) ? BitConverter.ToUInt32(file[stream..]) : 0;
    }

    /// <exception cref="InvalidDataException">Die Datei ist beschädigt oder kein Modell für Skyrim.</exception>
    public static NifFile Read(byte[] file)
    {
        if (StreamOf(file) == 0)
        {
            throw new InvalidDataException("Das ist kein Modell für Skyrim.");
        }

        using var reader = new BinaryReader(new MemoryStream(file), Encoding.Latin1);
        try
        {
            return Read(reader);
        }
        catch (Exception e) when (e is EndOfStreamException or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException("Das Modell ist beschädigt.", e);
        }
    }

    private static NifFile Read(BinaryReader reader)
    {
        var nif = new NifFile();
        reader.ReadBytes(HeaderLine.Length);
        nif._version = reader.ReadBytes(9);
        var count = reader.ReadInt32();
        nif.Stream = reader.ReadUInt32();
        nif._export = Enumerable.Range(0, 3).Select(_ => reader.ReadBytes(reader.ReadByte())).ToList();
        var types = Enumerable.Range(0, reader.ReadUInt16()).Select(_ => ReadText(reader)).ToList();
        var indices = Enumerable.Range(0, count).Select(_ => reader.ReadUInt16()).ToList();
        var sizes = Enumerable.Range(0, count).Select(_ => reader.ReadInt32()).ToList();
        var stringCount = reader.ReadInt32();
        reader.ReadInt32();
        nif.Strings = Enumerable.Range(0, stringCount).Select(_ => ReadText(reader)).ToList();
        nif._groups = Enumerable.Range(0, reader.ReadInt32()).Select(_ => reader.ReadUInt32()).ToList();
        // Das oberste Bit kennzeichnet nur Daten für PhysX.
        nif.Blocks = sizes.Select((size, i) => new NifBlock(types[indices[i] & 0x7FFF], ReadExactly(reader, size))).ToList();
        nif._footer = reader.ReadBytes((int)(reader.BaseStream.Length - reader.BaseStream.Position));
        // Am Ende stehen die Wurzeln: Anzahl und je eine Nummer.
        return nif._footer.Length < 4 || (nif._footer.Length - 4) / 4 < BitConverter.ToInt32(nif._footer) ? throw new EndOfStreamException() : nif;
    }

    public byte[] Write()
    {
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output, Encoding.Latin1);
        writer.Write(Encoding.ASCII.GetBytes(HeaderLine));
        writer.Write(_version);
        writer.Write(Blocks.Count);
        writer.Write(Stream);
        foreach (var text in _export)
        {
            writer.Write((byte)text.Length);
            writer.Write(text);
        }

        var names = Blocks.Select(block => block.Type).Distinct().ToList();
        writer.Write((ushort)names.Count);
        names.ForEach(name => WriteText(writer, name));
        Blocks.ForEach(block => writer.Write((ushort)names.IndexOf(block.Type)));
        Blocks.ForEach(block => writer.Write(block.Data.Length));
        writer.Write(Strings.Count);
        writer.Write(Strings.Select(text => text.Length).DefaultIfEmpty().Max());
        Strings.ForEach(text => WriteText(writer, text));
        writer.Write(_groups.Count);
        _groups.ForEach(writer.Write);
        Blocks.ForEach(block => writer.Write(block.Data));
        writer.Write(_footer);
        return output.ToArray();
    }

    public int Add(string type, byte[] data)
    {
        Blocks.Add(new NifBlock(type, data));
        return Blocks.Count - 1;
    }

    public int AddString(string text)
    {
        if (!Strings.Contains(text))
        {
            Strings.Add(text);
        }

        return Strings.IndexOf(text);
    }

    private static byte[] ReadExactly(BinaryReader reader, int count) =>
        reader.ReadBytes(count) is var bytes && bytes.Length == count ? bytes : throw new EndOfStreamException();

    public static string ReadText(BinaryReader reader) => Encoding.Latin1.GetString(ReadExactly(reader, reader.ReadInt32()));

    public static void WriteText(BinaryWriter writer, string text)
    {
        writer.Write(text.Length);
        writer.Write(Encoding.Latin1.GetBytes(text));
    }
}
