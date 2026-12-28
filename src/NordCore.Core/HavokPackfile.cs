using System.Buffers.Binary;
using System.Text;

namespace NordCore.Core;

/// <summary>
/// Ein Havok-Objekt im Speicher. Werte: byte[] für Zahlen und Zahlenlisten, byte[] ohne Nullzeichen für Texte,
/// HavokObject für Verweise, object?[] für alle anderen Listen. Was fehlt, ist null.
/// </summary>
internal sealed class HavokObject(HavokClass type)
{
    public HavokClass Type { get; } = type;

    public object?[] Values { get; } = new object?[type.Members.Length];

    public object? this[string member]
    {
        get => Values[IndexOf(member)];
        set => Values[IndexOf(member)] = value;
    }

    private int IndexOf(string member) => Array.FindIndex(Type.Members, item => item.Name == member);
}

/// <summary>Liest und schreibt Havoks Speicherabbilder mit 4 Byte großen Zeigern (altes Skyrim) und mit 8 Byte (Special Edition).</summary>
internal static class HavokPackfile
{
    private const int HeaderSize = 64;
    private const int SectionSize = 48;
    internal const int DeepestChain = 200;
    private const uint OwnsNothing = 0x80000000;
    private static readonly byte[] Magic = [0x57, 0xE0, 0xE0, 0x57, 0x10, 0xC0, 0xC0, 0x10];
    private static readonly byte[] Version = Encoding.ASCII.GetBytes("hk_2010.2.0-r1");

    public static bool IsPackfile(ReadOnlySpan<byte> start) => start.StartsWith(Magic);

    /// <exception cref="InvalidDataException">Die Datei ist beschädigt oder enthält unbekannte Klassen.</exception>
    public static HavokObject Read(byte[] file) => new Reader(file).Root();

    /// <summary>Alle Objekte der Datei in der Reihenfolge, in der sie dort stehen.</summary>
    /// <exception cref="InvalidDataException">Die Datei ist beschädigt oder enthält unbekannte Klassen.</exception>
    public static (HavokObject Root, IReadOnlyList<HavokObject> Objects) ReadAll(byte[] file)
    {
        var reader = new Reader(file);
        return (reader.Root(), reader.All());
    }

    private sealed class Reader
    {
        private readonly byte[] _file;
        private readonly int _start;
        private readonly int _length;
        private readonly Dictionary<int, int> _local = [];
        private readonly Dictionary<int, int> _global = [];
        private readonly Dictionary<int, string> _types = [];
        private readonly Dictionary<int, HavokObject> _objects = [];
        private readonly int _root;
        private readonly int _pointer;

        // Normalerweise wird jedes Byte einmal gelesen. Wer mehrfach auf dasselbe zeigt, will den Speicher füllen.
        private long _open;
        private int _depth;

        public Reader(byte[] file)
        {
            _file = file;
            if (file.Length < HeaderSize + (3 * SectionSize) || !IsPackfile(file) || file[16] is not (4 or 8) || !file.AsSpan(17, 3).SequenceEqual((byte[])[1, 0, 1])
                || !file.AsSpan(40, Version.Length).SequenceEqual(Version) || Int(20) != 3)
            {
                throw new InvalidDataException("Diese Havok-Fassung ist unbekannt.");
            }

            _pointer = file[16];
            var names = Section(0);
            var data = Section(2);
            (_start, _length) = (data.Start, data.Local);
            for (var at = data.Local; at + 8 <= data.Global && Int(data.Start + at) is >= 0 and var from; at += 8)
            {
                _local[from] = Int(data.Start + at + 4);
            }

            for (var at = data.Global; at + 12 <= data.Virtual && Int(data.Start + at) is >= 0 and var from; at += 12)
            {
                _global[from] = Int(data.Start + at + 8);
            }

            for (var at = data.Virtual; at + 12 <= data.End && Int(data.Start + at) is >= 0 and var from; at += 12)
            {
                _types[from] = Encoding.ASCII.GetString(TextAt(names.Start + Int(data.Start + at + 8)));
            }

            _root = Int(28);
            _open = 2L * file.Length;
        }

        public HavokObject Root() => ObjectAt(_root);

        public List<HavokObject> All() => _types.Keys.Order().Select(ObjectAt).ToList();

        private (int Start, int Local, int Global, int Virtual, int End) Section(int index)
        {
            var at = HeaderSize + (index * SectionSize) + 20;
            var result = (Start: Int(at), Local: Int(at + 4), Global: Int(at + 8), Virtual: Int(at + 12), End: Int(at + 16));
            return result.Start >= 0 && result.Local >= 0 && result.Local <= result.Global && result.Global <= result.Virtual
                && result.Virtual <= result.End && result.End <= _file.Length - result.Start ? result : throw Damaged();
        }

        private HavokObject ObjectAt(int at)
        {
            if (_objects.TryGetValue(at, out var known))
            {
                return known;
            }

            var name = _types.GetValueOrDefault(at) ?? throw Damaged();
            var type = HavokClasses.All.GetValueOrDefault(name) ?? throw new InvalidDataException($"Sie enthält {name}.");
            var result = _objects[at] = new HavokObject(type);
            if (++_depth > DeepestChain)
            {
                throw Damaged();
            }

            Fill(result, at);
            _depth--;
            return result;
        }

        private void Fill(HavokObject target, int at)
        {
            var offset = 0;
            for (var index = 0; index < target.Type.Members.Length; index++)
            {
                var member = target.Type.Members[index];
                var (size, align) = HavokClass.SizeOf(member, _pointer);
                offset = HavokClass.Round(offset, align);
                target.Values[index] = member.IsArray ? ArrayAt(member, at + offset) : ValueAt(member, at + offset);
                offset += size;
            }
        }

        private object? ValueAt(HavokMember member, int at)
        {
            switch (member.Kind)
            {
                case HavokKind.Header or HavokKind.End:
                    return null;
                case HavokKind.Value:
                    return Bytes(at, member.Size).ToArray();
                case HavokKind.Word:
                    return Bytes(at, _pointer).ToArray();
                case HavokKind.Text:
                    Bytes(at, _pointer);
                    return _local.TryGetValue(at, out var text) ? TextAt(_start + text).ToArray() : null;
                case HavokKind.Reference:
                    Bytes(at, _pointer);
                    return _global.TryGetValue(at, out var other) ? ObjectAt(other) : null;
                default:
                    var item = new HavokObject(member.Struct!);
                    Fill(item, at);
                    return item;
            }
        }

        private object? ArrayAt(HavokMember member, int at)
        {
            var count = BinaryPrimitives.ReadInt32LittleEndian(Bytes(at + _pointer, 4));
            if (count == 0)
            {
                return null;
            }

            var size = HavokClass.SizeOf(member with { IsArray = false }, _pointer).Size;
            if (!_local.TryGetValue(at, out var start) || count < 0 || (_open -= (long)count * size) < 0)
            {
                throw Damaged();
            }

            if (member.Kind == HavokKind.Value)
            {
                return Bytes(start, count * size).ToArray();
            }

            var items = new object?[count];
            for (var index = 0; index < count; index++)
            {
                items[index] = ValueAt(member with { IsArray = false }, start + (index * size));
            }

            return items;
        }

        private ReadOnlySpan<byte> Bytes(int at, int count) =>
            at >= 0 && count <= _length - at ? _file.AsSpan(_start + at, count) : throw Damaged();

        private ReadOnlySpan<byte> TextAt(int at)
        {
            var rest = at >= 0 && at < _file.Length ? _file.AsSpan(at) : throw Damaged();
            var end = rest.IndexOf((byte)0);
            return end >= 0 ? rest[..end] : throw Damaged();
        }

        private int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(_file.AsSpan(at));
    }

    /// <summary>Schreibt das Objekt mit allem, worauf es verweist, für die Special Edition.</summary>
    public static byte[] Write(HavokObject root) => Write(root, 8);

    /// <param name="pointer">Größe eines Zeigers: 8 für die Special Edition, 4 für das alte Spiel.</param>
    internal static byte[] Write(HavokObject root, int pointer) => new Writer(pointer).Write(root);

    private sealed class Writer(int pointer)
    {
        private readonly MemoryStream _data = new();
        private readonly List<(int From, int To)> _local = [];
        private readonly List<(int From, HavokObject To)> _global = [];
        private readonly Dictionary<HavokObject, int> _placed = [];
        private readonly List<(int At, string Name)> _types = [];
        private bool _isTight, _isBehavior;

        public byte[] Write(HavokObject root)
        {
            Place(root);
            var names = new MemoryStream();
            var nameAt = new Dictionary<string, int>();
            foreach (var (name, signature) in HavokClasses.Always.Concat(_types.Select(type => type.Name).Distinct().Select(name => (name, HavokClasses.All[name].Signature))))
            {
                Put(names, (int)signature);
                names.WriteByte(9);
                nameAt[name] = (int)names.Length;
                names.Write(Encoding.ASCII.GetBytes(name + '\0'));
            }

            Pad(names, 0xFF);
            Pad(_data, 0);
            var local = (int)_data.Length;
            foreach (var (from, to) in _local)
            {
                Put(_data, from, to);
            }

            Pad(_data, 0xFF);
            var global = (int)_data.Length;
            foreach (var (from, to) in _global)
            {
                Put(_data, from, 2, _placed[to]);
            }

            Pad(_data, 0xFF);
            var types = (int)_data.Length;
            foreach (var (at, name) in _types)
            {
                Put(_data, at, 0, nameAt[name]);
            }

            Pad(_data, 0xFF);
            var end = (int)_data.Length;

            var file = new MemoryStream();
            file.Write(Magic);
            Put(file, 0, 8);
            file.Write([(byte)pointer, 1, 0, 1]);
            Put(file, 3, 2, 0, 0, nameAt[root.Type.Name]);
            file.Write([.. Version, 0, 0xFF]);
            Put(file, 0, -1);
            var start = HeaderSize + (3 * SectionSize);
            var length = (int)names.Length;
            Section("__classnames__", start, length, length, length, length);
            Section("__types__", start + length, 0, 0, 0, 0);
            Section("__data__", start + length, local, global, types, end);
            names.WriteTo(file);
            _data.WriteTo(file);
            return file.ToArray();

            void Section(string name, int at, int localAt, int globalAt, int typesAt, int endAt)
            {
                var tag = new byte[20];
                Encoding.ASCII.GetBytes(name, tag);
                tag[19] = 0xFF;
                file.Write(tag);
                Put(file, at, localAt, globalAt, typesAt, endAt, endAt, endAt);
            }
        }

        // Havoks Reihenfolge: ein Objekt, seine Listen und Texte, dann alles, worauf es verweist.
        private void Place(HavokObject item)
        {
            if (_placed.ContainsKey(item))
            {
                return;
            }

            Pad(_data, 0);
            var at = _placed[item] = (int)_data.Length;
            _types.Add((at, item.Type.Name));
            _data.SetLength(at + item.Type.SizeWith(pointer).Size);
            _data.Position = _data.Length;
            Pad(_data, 0);
            var references = new List<HavokObject>();
            _isBehavior = item.Type.Name.StartsWith("hkb");
            Fill(item, at, references);
            references.ForEach(Place);
        }

        private void Fill(HavokObject item, int at, List<HavokObject> references)
        {
            var offset = 0;
            for (var index = 0; index < item.Type.Members.Length; index++)
            {
                var member = item.Type.Members[index];
                var (size, align) = HavokClass.SizeOf(member, pointer);
                offset = HavokClass.Round(offset, align);
                if (member.IsArray)
                {
                    FillArray(member, item.Values[index], at + offset, references);
                }
                else
                {
                    FillValue(member, item.Values[index], at + offset, references);
                }

                offset += size;
            }
        }

        private void FillValue(HavokMember member, object? value, int at, List<HavokObject> references)
        {
            switch (value)
            {
                case null:
                    break;
                case byte[] text when member.Kind == HavokKind.Text:
                    _local.Add((at, (int)_data.Length));
                    _data.Write(text);
                    _data.WriteByte(0);
                    // In Verhaltensdateien rücken die Texte einer Liste zusammen, erst hinter dem letzten wird aufgefüllt.
                    Pad(_data, 0, _isTight ? 2 : 16);
                    break;
                case byte[] bytes:
                    PutAt(at, bytes);
                    break;
                case HavokObject other when member.Kind == HavokKind.Reference:
                    _global.Add((at, other));
                    references.Add(other);
                    break;
                case HavokObject part:
                    Fill(part, at, references);
                    break;
            }
        }

        private void FillArray(HavokMember member, object? value, int at, List<HavokObject> references)
        {
            var size = HavokClass.SizeOf(member with { IsArray = false }, pointer).Size;
            var count = value switch { byte[] bytes => bytes.Length / size, object?[] items => items.Length, _ => 0 };
            var header = new byte[8];
            BinaryPrimitives.WriteInt32LittleEndian(header, count);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), (uint)count | OwnsNothing);
            PutAt(at + pointer, header);
            if (count == 0)
            {
                return;
            }

            var start = (int)_data.Length;
            _local.Add((at, start));
            if (value is byte[] content)
            {
                _data.Write(content);
                Pad(_data, 0);
                return;
            }

            _data.SetLength(start + (count * size));
            _data.Position = _data.Length;
            if (member.Kind == HavokKind.Reference)
            {
                Pad(_data, 0);
            }

            _isTight = _isBehavior;
            for (var index = 0; index < count; index++)
            {
                FillValue(member with { IsArray = false }, ((object?[])value!)[index], start + (index * size), references);
            }

            _isTight = false;
            Pad(_data, 0);
        }

        private void PutAt(int at, byte[] bytes)
        {
            _data.Position = at;
            _data.Write(bytes);
            _data.Position = _data.Length;
        }

        private static void Put(Stream target, params ReadOnlySpan<int> values)
        {
            Span<byte> buffer = stackalloc byte[4];
            foreach (var value in values)
            {
                BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
                target.Write(buffer);
            }
        }

        private static void Pad(Stream target, byte value, int size = 16)
        {
            while (target.Length % size != 0)
            {
                target.WriteByte(value);
            }
        }
    }

    private static InvalidDataException Damaged() => new("Die Datei ist beschädigt.");
}
