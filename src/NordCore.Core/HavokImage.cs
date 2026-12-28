using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace NordCore.Core;

/// <summary>
/// Eine Havok-Datei der Special Edition als Speicherabbild, das sich ergänzen lässt. Anders als <see cref="HavokPackfile"/> muss sie dafür
/// die enthaltenen Klassen nicht kennen: Alles Vorhandene bleibt an seinem Platz, Neues kommt ans Ende.
/// </summary>
internal sealed class HavokImage
{
    private const int DataSection = 64 + (2 * 48) + 20;
    private const uint Fixed = 0x8000_0000;

    private byte[] _start;
    private readonly List<byte> _data;
    private readonly Dictionary<int, int> _local = [];
    private readonly Dictionary<int, int> _global = [];
    private readonly Dictionary<int, int> _classes = [];
    private readonly Dictionary<int, string> _names = [];

    /// <exception cref="InvalidDataException">Die Datei ist beschädigt oder keine der Special Edition.</exception>
    public HavokImage(byte[] file)
    {
        if (file.Length < DataSection + 28 || !HavokPackfile.IsPackfile(file) || !file.AsSpan(16, 4).SequenceEqual((byte[])[8, 1, 0, 1]))
        {
            throw Damaged();
        }

        int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at));
        try
        {
            var (start, local, global, classes, end) = (Int(DataSection), Int(DataSection + 4), Int(DataSection + 8), Int(DataSection + 12), Int(DataSection + 16));
            if (start + end != file.Length)
            {
                throw Damaged();
            }

            _start = file[..start];
            _data = [.. file.AsSpan(start, local)];
            for (var at = start + local; at + 8 <= start + global && Int(at) >= 0; at += 8)
            {
                _local.Add(Int(at), Int(at + 4));
            }

            for (var at = start + global; at + 12 <= start + classes && Int(at) >= 0; at += 12)
            {
                _global.Add(Int(at), Int(at + 4) == 2 ? Int(at + 8) : throw Damaged());
            }

            var names = Int(64 + 20);
            for (var at = start + classes; at + 12 <= start + end && Int(at) >= 0; at += 12)
            {
                _classes.Add(Int(at), Int(at + 8));
                _names.TryAdd(Int(at + 8), Encoding.ASCII.GetString(Until0(file.AsSpan(names + Int(at + 8)))));
            }
        }
        catch (ArgumentException e)
        {
            throw Damaged(e);
        }
    }

    private static InvalidDataException Damaged(Exception? inner = null) => new("Die Verhaltensdatei ist beschädigt oder nicht für die Special Edition gemacht.", inner);

    private static ReadOnlySpan<byte> Until0(ReadOnlySpan<byte> text) => text.IndexOf((byte)0) is >= 0 and var end ? text[..end] : throw new ArgumentException("Text ohne Ende.");

    private Span<byte> Data(int at, int count) => at >= 0 && at <= _data.Count - count ? CollectionsMarshal.AsSpan(_data).Slice(at, count) : throw Damaged();

    public IEnumerable<int> Objects(string type) => _classes.Where(item => _names[item.Value] == type).Select(item => item.Key);

    public int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(Data(at, 4));

    public short Short(int at) => BinaryPrimitives.ReadInt16LittleEndian(Data(at, 2));

    public void Set(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(Data(at, 4), value);

    public void Set(int at, float value) => BinaryPrimitives.WriteSingleLittleEndian(Data(at, 4), value);

    public void Set(int at, byte value) => Data(at, 1)[0] = value;

    public string? Text(int at)
    {
        if (!_local.TryGetValue(at, out var text))
        {
            return null;
        }

        Data(text, 1);
        try
        {
            return Encoding.UTF8.GetString(Until0(CollectionsMarshal.AsSpan(_data)[text..]));
        }
        catch (ArgumentException e)
        {
            throw Damaged(e);
        }
    }

    public void SetText(int at, string value) => _local[at] = Append([.. Encoding.UTF8.GetBytes(value), 0]);

    /// <summary>Alle Objekte, auf die eins der Objekte direkt verweist.</summary>
    public ILookup<int, int> Links()
    {
        var starts = _classes.Keys.Order().ToList();
        return _global.OrderBy(link => link.Key).ToLookup(link => starts.BinarySearch(link.Key) is var place && place >= 0 ? starts[place] : starts[Math.Max(0, ~place - 1)], link => link.Value);
    }

    /// <summary>Das Objekt, auf das diese Stelle zeigt.</summary>
    public int? Target(int at) => _global.TryGetValue(at, out var target) ? target : null;

    public void SetTarget(int at, int? target)
    {
        _global.Remove(at);
        if (target is { } place)
        {
            _global.Add(at, place);
        }
    }

    /// <summary>Der Platz jedes Eintrags einer Liste.</summary>
    public List<int> Items(int array, int size)
    {
        var count = Int(array + 8);
        if (count == 0)
        {
            return [];
        }

        var start = _local.TryGetValue(array, out var found) && count > 0 && count <= _data.Count / size ? found : throw Damaged();
        Data(start, count * size);
        return Enumerable.Range(0, count).Select(index => start + (index * size)).ToList();
    }

    /// <summary>Verlängert eine Liste um leere Einträge. Sie zieht dafür ans Ende um.</summary>
    /// <returns>Der Platz der neuen Einträge.</returns>
    public List<int> Extend(int array, int size, int more)
    {
        var old = Items(array, size);
        if (more == 0)
        {
            return [];
        }

        var start = old.Count == 0 ? Append([]) : Copy(old[0], old.Count * size, move: true);
        Append(new byte[more * size], aligned: false);
        _local[array] = start;
        Set(array + 8, old.Count + more);
        Set(array + 12, unchecked((int)(Fixed | (uint)(old.Count + more))));
        return Items(array, size)[old.Count..];
    }

    /// <summary>Leert eine Liste, ohne ihren bisherigen Inhalt anzutasten. Eine Kopie teilt ihn sich sonst mit dem Vorbild.</summary>
    public void Clear(int array)
    {
        _local.Remove(array);
        Set(array + 8, 0);
        Set(array + 12, unchecked((int)Fixed));
    }

    /// <summary>Legt ein leeres Objekt an, auch wenn die Datei seine Klasse noch nicht kennt.</summary>
    /// <param name="signature">Havoks Prüfzahl der Klasse.</param>
    public int Create(string type, uint signature, int size)
    {
        var name = _names.FirstOrDefault(item => item.Value == type, new KeyValuePair<int, string>(-1, "")).Key;
        if (name < 0)
        {
            name = AddClass(type, signature);
        }

        var at = Append(new byte[size]);
        _classes.Add(at, name);
        return at;
    }

    // Die Namen der Klassen stehen am Anfang der Datei. Dahinter rückt alles nach.
    private int AddClass(string type, uint signature)
    {
        const int first = 64, second = first + 48, start = 20, end = 24;
        int Read(int at) => BinaryPrimitives.ReadInt32LittleEndian(_start.AsSpan(at));
        var (names, length) = (Read(first + start), Read(first + end));
        var at = 0;
        while (at + 5 < length && _start[names + at + 4] == 9)
        {
            at += 5 + Until0(_start.AsSpan(names + at + 5)).Length + 1;
        }

        List<byte> list = [.. _start.AsSpan(names, at), .. BitConverter.GetBytes(signature), 9, .. Encoding.ASCII.GetBytes(type), 0];
        Align(list, 16, 0xFF);
        byte[] result = [.. _start.AsSpan(0, names), .. list, .. _start.AsSpan(names + length)];
        for (var offset = end; offset < 48; offset += 4)
        {
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(first + offset), list.Count);
        }

        foreach (var section in new[] { second + start, DataSection })
        {
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(section), Read(section) + list.Count - length);
        }

        _start = result;
        _names.Add(at + 5, type);
        return at + 5;
    }

    /// <summary>Legt ein gleiches Objekt an, das auf dieselben anderen verweist.</summary>
    public int Clone(int source, int size)
    {
        var copy = Copy(source, size, move: false);
        _classes.Add(copy, _classes.TryGetValue(source, out var type) ? type : throw Damaged());
        return copy;
    }

    /// <summary>Übernimmt Inhalt und Verweise eines Listeneintrags.</summary>
    public void CopyItem(int source, int target, int size)
    {
        Data(source, size).CopyTo(Data(target, size));
        CopyLinks(source, target, size, move: false);
    }

    private int Copy(int source, int size, bool move)
    {
        var copy = Append(Data(source, size).ToArray());
        CopyLinks(source, copy, size, move);
        return copy;
    }

    private void CopyLinks(int source, int target, int size, bool move)
    {
        foreach (var links in (Dictionary<int, int>[])[_local, _global])
        {
            // Zeiger liegen immer auf einem Vielfachen von 8.
            for (var offset = 0; offset < size; offset += 8)
            {
                if (links.TryGetValue(source + offset, out var to))
                {
                    links[target + offset] = to;
                    if (move)
                    {
                        links.Remove(source + offset);
                    }
                }
            }
        }
    }

    private int Append(byte[] content, bool aligned = true)
    {
        Align(_data, aligned ? 16 : 1, 0);
        var at = _data.Count;
        _data.AddRange(content);
        return at;
    }

    private static void Align(List<byte> data, int size, byte fill)
    {
        while (data.Count % size != 0)
        {
            data.Add(fill);
        }
    }

    public byte[] Write()
    {
        List<byte> data = [.. _data];
        Align(data, 16, 0);
        void Table(IEnumerable<int[]> rows)
        {
            foreach (var value in rows.SelectMany(row => row))
            {
                data.AddRange(BitConverter.GetBytes(value));
            }

            Align(data, 16, 0xFF);
        }

        var local = data.Count;
        Table(_local.Select(item => (int[])[item.Key, item.Value]));
        var global = data.Count;
        Table(_global.Select(item => (int[])[item.Key, 2, item.Value]));
        var classes = data.Count;
        Table(_classes.Select(item => (int[])[item.Key, 0, item.Value]));
        var start = _start.ToArray();
        foreach (var (index, value) in new[] { local, global, classes, data.Count, data.Count, data.Count }.Index())
        {
            BinaryPrimitives.WriteInt32LittleEndian(start.AsSpan(DataSection + 4 + (index * 4)), value);
        }

        return [.. start, .. data];
    }
}
