using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace NordCore.Core;

/// <summary>
/// Liest Havoks Austauschformat, binär oder als XML. Es beschreibt seine Klassen selbst und nennt nur Werte,
/// die nicht null sind. Programme wie hkxcmd erzeugen es.
/// </summary>
internal static class HavokTagfile
{
    private static readonly byte[] Magic = [0x1E, 0x0D, 0xB0, 0xCA, 0xCE, 0xFA, 0x11, 0xD0];

    public static bool IsTagfile(ReadOnlySpan<byte> start) => start.StartsWith(Magic);

    /// <exception cref="InvalidDataException">Die Datei ist beschädigt oder enthält unbekannte Klassen.</exception>
    public static HavokObject Read(byte[] file) => new Reader(file).Root();

    private sealed record Member(string Name, int Type, int Count, string? Class)
    {
        public int Basic => Type & 15;

        public bool IsArray => (Type & 16) != 0;

        public bool IsTuple => (Type & 32) != 0;
    }

    private sealed record Class(string Name, List<Member> Members);

    private sealed class Reader(byte[] file)
    {
        private const int TagFile = 1;
        private const int TagClass = 2;
        private const int TagObject = 4;
        private const int TagEnd = 7;
        private const int MostItems = 1 << 22;

        // 0 nichts, 1 Byte, 2 ganze Zahl, 3 Kommazahl, 4 bis 7 Vektoren, 8 Verweis, 9 Struktur, 10 Text
        private const int Byte = 1, Whole = 2, Real = 3, Vector = 4, Reference = 8, Struct = 9, Text = 10;

        private readonly List<string> _texts = ["", ""];
        private readonly List<Class> _classes = [new Class("", [])];
        private readonly List<Dictionary<string, object?>> _objects = [];
        private int _at = Magic.Length;
        private int _items;
        private int _depth;

        public HavokObject Root()
        {
            var read = 0;
            for (var tag = Number(); tag != TagEnd; tag = Number())
            {
                switch (tag)
                {
                    case TagFile:
                        if (Number() != 3)
                        {
                            throw new InvalidDataException("Diese Havok-Fassung ist unbekannt.");
                        }

                        break;
                    case TagClass:
                        ReadClass();
                        break;
                    case TagObject:
                        ReadObject(ObjectAt(++read));
                        break;
                    default:
                        throw Damaged();
                }
            }

            return HavokBuilder.Build(read > 0 ? _objects[0] : throw Damaged());
        }

        private void ReadClass()
        {
            var name = String();
            Number();
            var parent = ClassAt(Number());
            var members = new List<Member>(parent.Members);
            for (var count = Count(); count > 0; count--)
            {
                var member = String();
                var type = Number();
                var tuple = (type & 32) != 0 ? Count() : 1;
                members.Add(new Member(member, type, tuple, (type & 15) is Reference or Struct ? String() : null));
            }

            _classes.Add(new Class(name, members));
        }

        private void ReadObject(Dictionary<string, object?> target)
        {
            var type = ClassAt(Number());
            target[HavokBuilder.Type] = type.Name;
            ReadMembers(type, target);
        }

        private void ReadMembers(Class type, Dictionary<string, object?> target)
        {
            if (++_depth > HavokPackfile.DeepestChain)
            {
                throw Damaged();
            }

            foreach (var member in Present(type))
            {
                target[member.Name] = member.IsArray ? ReadArray(member, Count())
                    : member.IsTuple ? ReadArray(member, member.Count)
                    : ReadValue(member);
            }

            _depth--;
        }

        // Ein Bit je Feld sagt, ob es gespeichert ist.
        private List<Member> Present(Class type)
        {
            var bits = Bytes((type.Members.Count + 7) / 8);
            return type.Members.Where((_, index) => (bits[index / 8] >> (index % 8) & 1) != 0).ToList();
        }

        private object? ReadValue(Member member)
        {
            switch (member.Basic)
            {
                case Byte:
                    return Bytes(1);
                case Whole:
                    return (long)Number();
                case Real:
                    return Bytes(4);
                case >= Vector and < Reference:
                    return Bytes(4 * 4 * (member.Basic - Vector + 1));
                case Reference:
                    return ReadReference();
                case Struct:
                    var item = new Dictionary<string, object?>();
                    ReadMembers(ClassNamed(member.Class!), item);
                    return item;
                case Text:
                    return Encoding.Latin1.GetBytes(String());
                default:
                    throw Damaged();
            }
        }

        // Verweise nennen die Nummer eines Objekts, das auch erst später kommen kann.
        private Dictionary<string, object?>? ReadReference() => Count() is > 0 and var index ? ObjectAt(index) : null;

        private Dictionary<string, object?> ObjectAt(int index)
        {
            // Jedes Objekt braucht mehrere Byte, eine höhere Nummer kann nicht stimmen.
            if (index > file.Length)
            {
                throw Damaged();
            }

            while (_objects.Count < index)
            {
                _objects.Add([]);
            }

            return _objects[index - 1];
        }

        private object ReadArray(Member member, int count)
        {
            if (member.Basic != Byte)
            {
                Spend(count);
            }

            switch (member.Basic)
            {
                case Byte:
                    return Bytes(count);
                case Whole:
                    Number();
                    var numbers = new long[count];
                    for (var index = 0; index < count; index++)
                    {
                        numbers[index] = Number();
                    }

                    return numbers;
                case Real:
                    return Bytes(checked(count * 4));
                case >= Vector and < Reference:
                    // Gespeichert sind oft weniger Zahlen je Vektor, der Rest ist null.
                    var full = 4 * (member.Basic - Vector + 1);
                    var stored = Number();
                    if (stored < 1 || stored > full)
                    {
                        throw Damaged();
                    }

                    var vectors = new byte[checked(count * full * 4)];
                    for (var index = 0; index < count; index++)
                    {
                        Bytes(stored * 4).CopyTo(vectors, index * full * 4);
                    }

                    return vectors;
                case Struct:
                    // Strukturen liegen feldweise: erst das erste Feld aller Einträge, dann das zweite.
                    var type = ClassNamed(member.Class!);
                    var items = new object?[count];
                    for (var index = 0; index < count; index++)
                    {
                        items[index] = new Dictionary<string, object?>();
                    }

                    foreach (var part in Present(type))
                    {
                        if (part.IsArray || part.IsTuple || part.Basic is not (Byte or Whole or Real or (>= Vector and < Reference)))
                        {
                            foreach (var item in items)
                            {
                                ((Dictionary<string, object?>)item!)[part.Name] = part.IsArray ? ReadArray(part, Count())
                                    : part.IsTuple ? ReadArray(part, part.Count)
                                    : ReadValue(part);
                            }

                            continue;
                        }

                        var column = ReadArray(part, count);
                        for (var index = 0; index < count; index++)
                        {
                            ((Dictionary<string, object?>)items[index]!)[part.Name] = column is long[] whole
                                ? whole[index]
                                : ((byte[])column).AsSpan(index * (((byte[])column).Length / count), ((byte[])column).Length / count).ToArray();
                        }
                    }

                    return items;
                default:
                    var list = new object?[count];
                    for (var index = 0; index < count; index++)
                    {
                        list[index] = ReadValue(member);
                    }

                    return list;
            }
        }

        private Class ClassAt(int index) => index >= 0 && index < _classes.Count ? _classes[index] : throw Damaged();

        private Class ClassNamed(string name) => _classes.Find(type => type.Name == name) ?? throw Damaged();

        private int Count() => Number() is >= 0 and var count && count <= file.Length ? count : throw Damaged();

        // Wenige Bytes können viele leere Einträge beschreiben, deshalb gilt eine Grenze für die ganze Datei.
        private void Spend(int count) => _items = count <= MostItems - _items ? _items + count : throw Damaged();

        // Das unterste Bit ist das Vorzeichen, das oberste sagt, ob noch ein Byte folgt.
        private int Number()
        {
            var first = Next();
            long value = first >> 1 & 63;
            var shift = 6;
            for (var last = first; (last & 128) != 0; shift += 7)
            {
                last = Next();
                value |= shift < 40 ? (long)(last & 127) << shift : throw Damaged();
            }

            return (int)((first & 1) != 0 ? -value : value);
        }

        // Schon genannte Texte stehen als negative Nummer da.
        private string String()
        {
            var length = Number();
            if (length <= 0)
            {
                return -length < _texts.Count ? _texts[-length] : throw Damaged();
            }

            var text = Encoding.Latin1.GetString(Bytes(length));
            _texts.Add(text);
            return text;
        }

        private int Next() => _at < file.Length ? file[_at++] : throw Damaged();

        private byte[] Bytes(int count)
        {
            if (count < 0 || count > file.Length - _at)
            {
                throw Damaged();
            }

            _at += count;
            return file.AsSpan(_at - count, count).ToArray();
        }
    }

    /// <summary>Dasselbe Format als Text.</summary>
    /// <exception cref="InvalidDataException">Die Datei ist beschädigt oder enthält unbekannte Klassen.</exception>
    public static HavokObject ReadXml(byte[] file)
    {
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(file), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true });
            var root = XDocument.Load(reader).Root;
            if (root?.Name.LocalName != "hktagfile")
            {
                throw new InvalidDataException("Diese Havok-Fassung ist unbekannt.");
            }

            var elements = root.Elements("object").ToList();
            var objects = elements.ToDictionary(
                item => (string)item.Attribute("id")!, item => new Dictionary<string, object?> { [HavokBuilder.Type] = (string)item.Attribute("type")! });
            foreach (var element in elements)
            {
                FillXml(element, objects[(string)element.Attribute("id")!], objects, 0);
            }

            return HavokBuilder.Build(objects.Values.FirstOrDefault() ?? throw Damaged());
        }
        catch (Exception e) when (e is XmlException or ArgumentException or KeyNotFoundException or FormatException or OverflowException)
        {
            throw new InvalidDataException("Die Datei ist beschädigt.", e);
        }
    }

    private static void FillXml(XElement source, Dictionary<string, object?> target, Dictionary<string, Dictionary<string, object?>> objects, int depth)
    {
        foreach (var element in source.Elements())
        {
            target[(string?)element.Attribute("name") ?? throw Damaged()] = XmlValue(element, objects, depth);
        }
    }

    private static object? XmlValue(XElement element, Dictionary<string, Dictionary<string, object?>> objects, int depth)
    {
        if (depth > HavokPackfile.DeepestChain)
        {
            throw Damaged();
        }

        var text = element.Value.Trim();
        switch (element.Name.LocalName)
        {
            case "ref":
                return text is "null" or "#0000" or "" ? null : objects[text];
            case "string":
                return Encoding.UTF8.GetBytes(element.Value);
            case "struct":
                var item = new Dictionary<string, object?>();
                FillXml(element, item, objects, depth + 1);
                return item;
            case "int" or "byte":
                return long.Parse(text, CultureInfo.InvariantCulture);
            case "real" or "vec4" or "vec8" or "vec12" or "vec16":
                return XmlReals(text);
            case "array" or "tuple" when element.HasElements:
                // Zahlen und Vektoren als Bytes, alles andere als Liste.
                var items = element.Elements().Select(part => XmlValue(part, objects, depth + 1)).ToArray();
                return items.All(part => part is byte[]) && element.Elements().First().Name.LocalName != "string"
                    ? items.SelectMany(part => (byte[])part!).ToArray()
                    : items.All(part => part is long) ? items.Select(part => (long)part!).ToArray() : items;
            case "array" or "tuple":
                return text.Length == 0 ? Array.Empty<byte>()
                    : text.Contains('x') ? XmlReals(text)
                    : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(part => long.Parse(part, CultureInfo.InvariantCulture)).ToArray();
            default:
                throw Damaged();
        }
    }

    // Kommazahlen stehen als x3f800000 da, damit nichts gerundet wird.
    private static byte[] XmlReals(string text)
    {
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var result = new byte[parts.Length * 4];
        for (var index = 0; index < parts.Length; index++)
        {
            var bits = parts[index].StartsWith('x')
                ? uint.Parse(parts[index].AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                : BitConverter.SingleToUInt32Bits(float.Parse(parts[index], CultureInfo.InvariantCulture));
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(index * 4), bits);
        }

        return result;
    }

    private static InvalidDataException Damaged() => new("Die Datei ist beschädigt.");
}

/// <summary>Überträgt Werte mit Namen in die festen Klassen der Special Edition.</summary>
internal static class HavokBuilder
{
    /// <summary>Unter diesem Namen steht die Klasse eines Objekts.</summary>
    public const string Type = "";

    public static HavokObject Build(Dictionary<string, object?> root) => ObjectOf(root, new(ReferenceEqualityComparer.Instance), 0);

    private static HavokObject ObjectOf(Dictionary<string, object?> source, Dictionary<object, HavokObject> known, int depth)
    {
        if (known.TryGetValue(source, out var done))
        {
            return done;
        }

        if (depth > HavokPackfile.DeepestChain)
        {
            throw Damaged();
        }

        var name = source.GetValueOrDefault(Type) as string ?? throw Damaged();
        var type = HavokClasses.All.GetValueOrDefault(name) ?? throw new InvalidDataException($"Sie enthält {name}.");
        var result = known[source] = new HavokObject(type);
        Fill(result, source, known, depth);
        return result;
    }

    private static void Fill(HavokObject target, Dictionary<string, object?> source, Dictionary<object, HavokObject> known, int depth)
    {
        // Ein Feld, das NordCore nicht kennt, darf nicht still verloren gehen.
        if (source.Keys.FirstOrDefault(name => name != Type && target.Type.Members.All(member => member.Name != name)) is { } unknown)
        {
            throw new InvalidDataException($"Sie enthält {target.Type.Name}.{unknown}.");
        }

        for (var index = 0; index < target.Type.Members.Length; index++)
        {
            var member = target.Type.Members[index];
            var value = source.GetValueOrDefault(member.Name);
            target.Values[index] = value is null || member.Kind == HavokKind.Header ? null
                : !member.IsArray ? ValueOf(member, value, known, depth)
                : member.Kind == HavokKind.Value ? NumbersOf(member, value)
                : value is object?[] items ? items.Select(item => item is null ? null : ValueOf(member, item, known, depth)).ToArray()
                : value is Array { Length: 0 } ? null
                : throw Damaged();
        }
    }

    private static object ValueOf(HavokMember member, object value, Dictionary<object, HavokObject> known, int depth)
    {
        switch (member.Kind, value)
        {
            case (HavokKind.Value, _):
                return NumbersOf(member, value) is { } bytes && bytes.Length == member.Size ? bytes : throw Damaged();
            case (HavokKind.Text, byte[] text):
                return text;
            case (HavokKind.Reference, Dictionary<string, object?> other):
                return ObjectOf(other, known, depth + 1);
            case (HavokKind.Struct, Dictionary<string, object?> part):
                // Ältere Fassungen verweisen auf Objekte, wo neue eine Struktur einbetten.
                var result = new HavokObject(member.Struct!);
                Fill(result, part, known, depth + 1);
                return result;
            default:
                throw Damaged();
        }
    }

    private static byte[] NumbersOf(HavokMember member, object value)
    {
        if (value is byte[] bytes)
        {
            return bytes.Length % member.Size == 0 ? bytes : throw Damaged();
        }

        var numbers = value switch { long one => [one], long[] many => many, _ => throw Damaged() };
        if (member.Size > 4)
        {
            throw Damaged();
        }

        var result = new byte[numbers.Length * member.Size];
        Span<byte> buffer = stackalloc byte[8];
        for (var index = 0; index < numbers.Length; index++)
        {
            BinaryPrimitives.WriteInt64LittleEndian(buffer, numbers[index]);
            buffer[..member.Size].CopyTo(result.AsSpan(index * member.Size));
        }

        return result;
    }

    private static InvalidDataException Damaged() => new("Die Datei ist beschädigt.");
}
