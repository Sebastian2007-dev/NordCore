using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace NordCore.Core;

/// <summary>Ein Eintrag aus einem Plugin. Version ist die Fassung seines Aufbaus und gehört immer zu den Feldern.</summary>
internal sealed record GameRecord(string Kind, uint Id, ushort Version, string Name, byte[] Data, uint Flags = 0)
{
    /// <summary>Zerlegt den Eintrag in seine Felder.</summary>
    public List<(string Type, byte[] Data)> Fields()
    {
        var fields = new List<(string, byte[])>();
        var large = -1;
        for (var offset = 0; offset + 6 <= Data.Length;)
        {
            var type = Encoding.ASCII.GetString(Data, offset, 4);
            int length = BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(offset + 4));
            offset += 6;
            if (type == "XXXX" && length == 4)
            {
                // Die Länge des nächsten Felds passt nicht in 16 Bit und steht deshalb hier.
                large = BinaryPrimitives.ReadInt32LittleEndian(Data.AsSpan(offset));
                offset += length;
                continue;
            }

            length = large >= 0 ? large : length;
            large = -1;
            if (length > Data.Length - offset)
            {
                throw new InvalidDataException($"{Name} ist beschädigt.");
            }

            fields.Add((type, Data.AsSpan(offset, length).ToArray()));
            offset += length;
        }

        return fields;
    }
}

/// <summary>Die Gegenstände, Weltobjekte, Verzauberungen, Werkbänke, Böden und Klimate aus Skyrim.esm nach ihrem Namen im Creation Kit. Die Datei wird nur gelesen.</summary>
internal sealed class GameRecords
{
    public const string FileName = "Skyrim.esm";

    private const string Textures = "TXST";

    private static readonly HashSet<string> Kinds = ["WEAP", "ARMO", "AMMO", "ALCH", "INGR", "BOOK", "MISC", "SLGM", "ENCH", "KYWD", "COBJ",
        "STAT", "MSTT", "ACTI", "CONT", "FURN", "DOOR", "FLOR", "LIGH", "ARMA", "TREE", "LTEX", "WATR", "CLMT", "MUSC", "NPC_", Textures];

    private readonly Dictionary<string, GameRecord> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<uint, GameRecord> _byId = [];

    public GameRecords(string file)
    {
        if (!File.Exists(file))
        {
            throw new InvalidDataException($"{FileName} fehlt im Spielordner. Ohne sie kann NordCore keine eigenen Gegenstände oder Welten bauen.");
        }

        using var stream = File.OpenRead(file);
        var header = new byte[24];
        while (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length)
        {
            long size = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4));
            var isGroup = header.AsSpan(0, 4).SequenceEqual("GRUP"u8);
            size -= isGroup ? header.Length : 0;
            if (size < 0 || size > stream.Length - stream.Position)
            {
                throw new InvalidDataException($"{FileName} ist beschädigt.");
            }

            if (!isGroup || !Kinds.Contains(Encoding.ASCII.GetString(header, 8, 4)))
            {
                stream.Seek(size, SeekOrigin.Current);
                continue;
            }

            var group = new byte[size];
            stream.ReadExactly(group);
            ReadGroup(group);
        }
    }

    private void ReadGroup(byte[] group)
    {
        const uint compressed = 0x40000;
        for (var offset = 0; offset + 24 <= group.Length;)
        {
            var head = group.AsSpan(offset, 24);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(head[4..]);
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(head[8..]);
            if (size > group.Length - offset - 24)
            {
                throw new InvalidDataException($"{FileName} ist beschädigt.");
            }

            ReadOnlySpan<byte> data = group.AsSpan(offset + 24, (int)size);
            if ((flags & compressed) != 0)
            {
                // Vor allem Figuren sind gepackt. Vorn steht die Größe, die braucht es hier nicht.
                using var unpacked = new MemoryStream();
                using var zlib = new ZLibStream(new MemoryStream(group, offset + 24 + 4, Math.Max(0, (int)size - 4)), CompressionMode.Decompress);
                zlib.CopyTo(unpacked);
                data = unpacked.ToArray();
            }

            if (data.Length >= 6 && data[..4].SequenceEqual("EDID"u8)
                && BinaryPrimitives.ReadUInt16LittleEndian(data[4..]) is var length and > 1 && length <= data.Length - 6)
            {
                var name = Encoding.ASCII.GetString(data.Slice(6, length - 1));
                var record = new GameRecord(Encoding.ASCII.GetString(head[..4]), BinaryPrimitives.ReadUInt32LittleEndian(head[12..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(head[20..]), name, data.ToArray(), flags);
                // Texturen gibt es nur als Teil von etwas anderem. Manche heißen genauso wie der Boden, zu dem sie gehören.
                if (record.Kind != Textures)
                {
                    _byName[name] = record;
                }

                _byId[record.Id] = record;
            }

            offset += 24 + (int)size;
        }
    }

    public GameRecord? Find(string name) => _byName.GetValueOrDefault(name);

    public GameRecord? Find(uint id) => _byId.GetValueOrDefault(id);

    /// <summary>Der ähnlichste Name als fertiger Satz, sonst leer.</summary>
    public string Suggest(string name)
    {
        var limit = Math.Clamp(name.Length / 4, 1, 3);
        var best = _byName.Keys.Where(other => Math.Abs(other.Length - name.Length) <= limit)
            .Select(other => (Name: other, Distance: Distance(name.ToLowerInvariant(), other.ToLowerInvariant())))
            .Where(other => other.Distance <= limit).OrderBy(other => other.Distance).ThenBy(other => other.Name, StringComparer.Ordinal).FirstOrDefault();
        return best.Name is null ? "" : $" Meintest du „{best.Name}“?";
    }

    // Wie viele Buchstaben man ändern, vertauschen, einfügen oder löschen muss.
    private static int Distance(string a, string b)
    {
        var table = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++)
        {
            for (var j = 0; j <= b.Length; j++)
            {
                table[i, j] = i == 0 || j == 0 ? i + j
                    : Math.Min(Math.Min(table[i - 1, j], table[i, j - 1]) + 1, table[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    table[i, j] = Math.Min(table[i, j], table[i - 2, j - 2] + 1);
                }
            }
        }

        return table[a.Length, b.Length];
    }
}
