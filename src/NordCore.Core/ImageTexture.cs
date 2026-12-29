using System.Buffers.Binary;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NordCore.Core;

/// <summary>Macht aus einem PNG- oder JPG-Bild eine Textur für Skyrim (DDS): 32 Bit mit Alpha, verlustfrei und mit allen Verkleinerungen.</summary>
internal static class ImageTexture
{
    private const int LargestSide = 4096;
    private const int HeaderSize = 128;

    public static bool IsImage(string file) => Path.GetExtension(file).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg";

    /// <exception cref="InvalidDataException">Das Bild ist nicht lesbar oder zu groß.</exception>
    public static byte[] ToDds(byte[] image)
    {
        try
        {
            var frame = BitmapDecoder.Create(new MemoryStream(image), BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            if (frame.PixelWidth > LargestSide || frame.PixelHeight > LargestSide)
            {
                throw new InvalidDataException($"Das Bild ist zu groß, höchstens {LargestSide} × {LargestSide} Punkte gehen.");
            }

            var (width, height) = (NearestPower(frame.PixelWidth), NearestPower(frame.PixelHeight));
            BitmapSource source = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            if ((width, height) != (frame.PixelWidth, frame.PixelHeight))
            {
                source = new TransformedBitmap(source, new ScaleTransform((double)width / frame.PixelWidth, (double)height / frame.PixelHeight));
                // Je nach Rundung kann ein Punkt fehlen oder zu viel sein.
                (width, height) = (source.PixelWidth == width ? width : throw new ArgumentException("Breite"), source.PixelHeight == height ? height : throw new ArgumentException("Höhe"));
            }

            var pixels = new byte[width * height * 4];
            source.CopyPixels(pixels, width * 4, 0);
            return Write(pixels, width, height);
        }
        catch (Exception e) when (e is NotSupportedException or FormatException or ArgumentException or IOException or OverflowException or System.Runtime.InteropServices.COMException)
        {
            throw new InvalidDataException("Das Bild ist nicht lesbar. Speichere es noch einmal als PNG.", e);
        }
    }

    /// <summary>Eine einfarbige Textur, 4 × 4 Punkte.</summary>
    public static byte[] Plain(byte red, byte green, byte blue, byte alpha) =>
        Write(Enumerable.Range(0, 16).SelectMany(_ => new[] { blue, green, red, alpha }).ToArray(), 4, 4);

    /// <summary>Die durchschnittliche Farbe einer Textur. Sie steht in der kleinsten Verkleinerung. Null bei einem unbekannten Format.</summary>
    public static (byte Red, byte Green, byte Blue)? AverageOf(byte[] dds)
    {
        if (dds.Length < HeaderSize + 16 || !dds.AsSpan(0, 4).SequenceEqual("DDS "u8))
        {
            return null;
        }

        // Bei DXT3 und DXT5 steht vor den Farben das Alpha. Der letzte Block endet immer mit den Farben.
        var format = dds.AsSpan(84, 4);
        if (!format.SequenceEqual("DXT1"u8) && !format.SequenceEqual("DXT3"u8) && !format.SequenceEqual("DXT5"u8))
        {
            return format.SequenceEqual(new byte[4]) && dds[88] == 32 ? (dds[^2], dds[^3], dds[^4]) : null;
        }

        var block = dds.AsSpan(dds.Length - 8);
        static (int, int, int) Parts(ushort color) => ((color >> 11) * 255 / 31, (color >> 5 & 63) * 255 / 63, (color & 31) * 255 / 31);
        var (first, second) = (BinaryPrimitives.ReadUInt16LittleEndian(block), BinaryPrimitives.ReadUInt16LittleEndian(block[2..]));
        var ((r1, g1, b1), (r2, g2, b2)) = (Parts(first), Parts(second));
        // Wie viele Sechstel von der zweiten Farbe kommen. Bei DXT1 bedeutet die Reihenfolge, ob es drei oder vier Stufen sind.
        var hasFour = first > second || !format.SequenceEqual("DXT1"u8);
        var share = (block[4] & 3) switch { 0 => 0, 1 => 6, 2 => hasFour ? 2 : 3, _ => hasFour ? 4 : 3 };
        byte Mix(int a, int b) => (byte)((a * (6 - share) + b * share) / 6);
        return (Mix(r1, r2), Mix(g1, g2), Mix(b1, b2));
    }

    // Skyrim braucht Seiten wie 512, 1024 oder 2048.
    private static int NearestPower(int side) => Math.Max(4, 1 << (int)Math.Round(Math.Log2(side)));

    /// <param name="pixels">Blau, Grün, Rot, Alpha je Punkt.</param>
    public static byte[] Write(byte[] pixels, int width, int height)
    {
        var levels = new List<byte[]> { pixels };
        for (var (w, h) = (width, height); w > 1 || h > 1; (w, h) = (Math.Max(1, w / 2), Math.Max(1, h / 2)))
        {
            levels.Add(Halve(levels[^1], w, h));
        }

        var header = new byte[HeaderSize];
        void Set(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(offset), value);
        "DDS "u8.CopyTo(header);
        Set(4, 124);
        // Größe, Zeilenlänge, Farbformat und Verkleinerungen sind angegeben.
        Set(8, 0x2100F);
        Set(12, (uint)height);
        Set(16, (uint)width);
        Set(20, (uint)width * 4);
        Set(28, (uint)levels.Count);
        Set(76, 32);
        Set(80, 0x41);
        Set(88, 32);
        Set(92, 0xFF0000);
        Set(96, 0xFF00);
        Set(100, 0xFF);
        Set(104, 0xFF000000);
        Set(108, 0x401008);
        return [.. header, .. levels.SelectMany(level => level)];
    }

    private static byte[] Halve(byte[] pixels, int width, int height)
    {
        var (w, h) = (Math.Max(1, width / 2), Math.Max(1, height / 2));
        var result = new byte[w * h * 4];
        var (dx, dy) = (width > 1 ? 4 : 0, height > 1 ? width * 4 : 0);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var from = y * (height / h) * width * 4 + x * (width / w) * 4;
                for (var k = 0; k < 4; k++)
                {
                    result[(y * w + x) * 4 + k] = (byte)((pixels[from + k] + pixels[from + dx + k] + pixels[from + dy + k] + pixels[from + dx + dy + k] + 2) / 4);
                }
            }
        }

        return result;
    }
}
