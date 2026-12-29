using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NordCore.Core;

/// <summary>Die Bildpunkte eines PNG- oder JPG-Bildes, von oben links nach unten rechts.</summary>
internal sealed class ImagePixels
{
    private readonly ushort[] _gray;
    private readonly byte[] _colors;

    /// <summary>Mehr als 256 Graustufen.</summary>
    public bool IsFine { get; }

    public int Width { get; }

    public int Height { get; }

    private ImagePixels(BitmapSource image)
    {
        (Width, Height) = (image.PixelWidth, image.PixelHeight);
        IsFine = image.Format.BitsPerPixel is 16 or 48 or 64 or 128 && image.Format != PixelFormats.Bgr565 && image.Format != PixelFormats.Bgr555;
        _colors = new byte[Width * Height * 4];
        new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0).CopyPixels(_colors, Width * 4, 0);
        _gray = new ushort[Width * Height];
        if (IsFine)
        {
            new FormatConvertedBitmap(image, PixelFormats.Gray16, null, 0).CopyPixels(_gray, Width * 2, 0);
            return;
        }

        // Selbst gerechnet, denn Windows würde Grau beim Umwandeln leicht verändern.
        for (var at = 0; at < _gray.Length; at++)
        {
            _gray[at] = (ushort)((_colors[at * 4] * 29 + _colors[at * 4 + 1] * 150 + _colors[at * 4 + 2] * 77) * 257 / 256);
        }
    }

    /// <exception cref="InvalidDataException">Das Bild ist nicht lesbar.</exception>
    public static ImagePixels Read(byte[] data)
    {
        try
        {
            return new(BitmapDecoder.Create(new MemoryStream(data), BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0]);
        }
        catch (Exception e) when (e is NotSupportedException or FormatException or ArgumentException or IOException or OverflowException or System.Runtime.InteropServices.COMException)
        {
            throw new InvalidDataException("Das Bild ist nicht lesbar. Speichere es noch einmal als PNG.", e);
        }
    }

    /// <summary>Von 0 (schwarz) bis 1 (weiß).</summary>
    public double Gray(int x, int y) => _gray[y * Width + x] / (double)ushort.MaxValue;

    public (byte Red, byte Green, byte Blue) Color(int x, int y) => (_colors[(y * Width + x) * 4 + 2], _colors[(y * Width + x) * 4 + 1], _colors[(y * Width + x) * 4]);
}
