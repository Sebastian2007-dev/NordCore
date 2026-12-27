using System.IO.Compression;
using System.Text;

namespace NordCore.Core.Tests;

internal static class ModTestFiles
{
    public static string Zip(string folder, string name, params (string Path, byte[] Content)[] files)
    {
        var file = Path.Combine(folder, name);
        using var archive = ZipFile.Open(file, ZipArchiveMode.Create);
        foreach (var (path, content) in files)
        {
            using var stream = archive.CreateEntry(path).Open();
            stream.Write(content);
        }

        return file;
    }

    public static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);

    public static byte[] Plugin(bool master, params string[] masters)
    {
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        writer.Write("HEDR"u8);
        writer.Write((ushort)12);
        writer.Write(new byte[12]);
        foreach (var name in masters)
        {
            writer.Write("MAST"u8);
            writer.Write((ushort)(name.Length + 1));
            writer.Write(Encoding.Latin1.GetBytes(name + "\0"));
            writer.Write("DATA"u8);
            writer.Write((ushort)8);
            writer.Write(new byte[8]);
        }

        using var file = new MemoryStream();
        using var header = new BinaryWriter(file);
        header.Write("TES4"u8);
        header.Write((uint)data.Length);
        header.Write(master ? 1u : 0u);
        header.Write(new byte[12]);
        header.Write(data.ToArray());
        return file.ToArray();
    }
}
