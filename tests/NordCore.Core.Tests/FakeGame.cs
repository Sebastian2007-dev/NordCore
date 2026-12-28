using System.Text;

namespace NordCore.Core.Tests;

/// <summary>Kleine, selbst gebaute Dateien im Aufbau von Skyrims eigenen.</summary>
internal static class FakeGame
{
    /// <summary>Ein BSA-Archiv. Jede zweite Datei ist gepackt, damit beide Wege vorkommen.</summary>
    public static byte[] Archive(params (string Path, byte[] Content)[] files)
    {
        const uint toggled = 0x4000_0000;
        var stored = files.Select((file, index) => index % 2 == 0 ? file.Content : Packed(file.Content)).ToList();
        var names = files.Select(file => Path.GetFileName(file.Path) + "\0").ToList();
        var folders = files.Select(file => Path.GetDirectoryName(file.Path)! + "\0").ToList();
        var start = 36 + (files.Length * 24) + folders.Sum(folder => 1 + folder.Length + 16) + names.Sum(name => name.Length);
        using var result = new MemoryStream();
        using var writer = new BinaryWriter(result, Encoding.Latin1);
        foreach (var value in new[] { 0x00415342, 105, 36, 3, files.Length, files.Length, folders.Sum(folder => folder.Length), names.Sum(name => name.Length), 0 })
        {
            writer.Write(value);
        }

        foreach (var _ in files)
        {
            writer.Write(0L);
            writer.Write(1);
            writer.Write(new byte[12]);
        }

        for (var i = 0; i < files.Length; i++)
        {
            writer.Write((byte)folders[i].Length);
            writer.Write(folders[i].ToCharArray());
            writer.Write(0L);
            writer.Write((uint)stored[i].Length | (i % 2 == 0 ? 0 : toggled));
            writer.Write(start + stored.Take(i).Sum(item => item.Length));
        }

        names.ForEach(name => writer.Write(name.ToCharArray()));
        stored.ForEach(writer.Write);
        return result.ToArray();
    }

    private static byte[] Packed(byte[] content) =>
        [.. BitConverter.GetBytes(content.Length), 0x04, 0x22, 0x4D, 0x18, 0x40, 0x70, 0, .. BitConverter.GetBytes((uint)content.Length | 0x8000_0000), .. content, 0, 0, 0, 0];

    /// <summary>Eine Havok-Datei aus Objekten beliebiger Klassen: Zahlen, Texte, Verweise und Listen an festen Stellen.</summary>
    internal sealed class Havok
    {
        private readonly MemoryStream _data = new();
        private readonly List<(int From, int To)> _local = [], _global = [], _types = [];
        private readonly StringBuilder _names = new();

        public int Add(string type, int size)
        {
            var at = Append(new byte[size]);
            _types.Add((at, _names.Length + 5));
            _names.Append("\0\0\0\0\t").Append(type).Append('\0');
            return at;
        }

        private int Append(byte[] content)
        {
            _data.Position = _data.Length;
            while (_data.Position % 16 != 0)
            {
                _data.WriteByte(0);
            }

            var at = (int)_data.Position;
            _data.Write(content);
            return at;
        }

        public Havok Set(int at, params int[] values)
        {
            _data.Position = at;
            foreach (var value in values)
            {
                _data.Write(BitConverter.GetBytes(value));
            }

            return this;
        }

        public Havok Text(int at, string text)
        {
            _local.Add((at, Append([.. Encoding.UTF8.GetBytes(text), 0])));
            return this;
        }

        public Havok Link(int at, int target)
        {
            _global.Add((at, target));
            return this;
        }

        public int List(int at, int size, int count)
        {
            var start = Append(new byte[size * count]);
            _local.Add((at, start));
            Set(at + 8, count, unchecked((int)0x8000_0000) | count);
            return start;
        }

        public void Texts(int at, params string[] texts)
        {
            var start = List(at, 8, texts.Length);
            for (var i = 0; i < texts.Length; i++)
            {
                Text(start + (i * 8), texts[i]);
            }
        }

        public byte[] Write()
        {
            static byte[] Table(IEnumerable<int> values)
            {
                var bytes = values.SelectMany(BitConverter.GetBytes).ToList();
                while (bytes.Count % 16 != 0)
                {
                    bytes.Add(0xFF);
                }

                return bytes.ToArray();
            }

            Append([]);
            var (local, global, types) = (Table(_local.SelectMany(item => (int[])[item.From, item.To])), Table(_global.SelectMany(item => (int[])[item.From, 2, item.To])),
                Table(_types.SelectMany(item => (int[])[item.From, 0, item.To])));
            var names = Encoding.ASCII.GetBytes(_names.ToString().PadRight((_names.Length + 15) / 16 * 16, '\0'));
            var (start, end) = (208 + names.Length, (int)_data.Length);
            static byte[] Section(params int[] values) => [.. new byte[20], .. values.SelectMany(BitConverter.GetBytes)];
            var (first, second, third) = (end + local.Length, end + local.Length + global.Length, end + local.Length + global.Length + types.Length);
            return
            [
                0x57, 0xE0, 0xE0, 0x57, 0x10, 0xC0, 0xC0, 0x10, 0, 0, 0, 0, 8, 0, 0, 0, 8, 1, 0, 1, 3, 0, 0, 0, .. new byte[16], .. "hk_2010.2.0-r1"u8, .. new byte[10],
                .. Section(208, names.Length, names.Length, names.Length, names.Length, names.Length, names.Length), .. Section(start, 0, 0, 0, 0, 0, 0),
                .. Section(start, end, first, second, third, third, third), .. names, .. _data.ToArray(), .. local, .. global, .. types,
            ];
        }
    }
}
