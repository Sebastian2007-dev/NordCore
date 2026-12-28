using System.Buffers.Binary;

namespace NordCore.Core;

/// <summary>Bringt unkomprimierte Texturen, die Skyrim SE nicht lesen kann (16 und 24 Bit, 32 Bit ohne Alpha), auf 32 Bit mit Alpha.</summary>
internal static class LegacyTexture
{
    private const int HeaderSize = 128;
    private const uint HasPitch = 0x8, HasLinearSize = 0x80000;
    private const uint HasAlpha = 0x1, IsCompressed = 0x4, IsRgb = 0x40;

    public static bool IsLegacy(ReadOnlySpan<byte> file) => file.Length >= HeaderSize && file.StartsWith("DDS "u8)
        && Read(file, 80) is var kind && (kind & IsRgb) != 0 && (kind & IsCompressed) == 0
        && Read(file, 88) is var bits && (bits is 16 or 24 || (bits == 32 && ((kind & HasAlpha) == 0 || Read(file, 104) == 0)));

    public static byte[] Convert(byte[] file)
    {
        var width = (int)Read(file, 88) / 8;
        var masks = new[] { Read(file, 100), Read(file, 96), Read(file, 92), (Read(file, 80) & HasAlpha) != 0 ? Read(file, 104) : 0 };
        var count = (file.Length - HeaderSize) / width;
        var result = new byte[HeaderSize + count * 4];
        file.AsSpan(0, HeaderSize).CopyTo(result);
        void Set(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(offset), value);
        Set(8, (Read(file, 8) & ~HasLinearSize) | HasPitch);
        Set(20, Read(file, 16) * 4);
        Set(80, IsRgb | HasAlpha);
        Set(88, 32);
        Set(92, 0xFF0000);
        Set(96, 0xFF00);
        Set(100, 0xFF);
        Set(104, 0xFF000000);
        for (var i = 0; i < count; i++)
        {
            var pixel = 0u;
            for (var k = 0; k < width; k++)
            {
                pixel |= (uint)file[HeaderSize + i * width + k] << (8 * k);
            }

            for (var k = 0; k < 4; k++)
            {
                var mask = masks[k];
                result[HeaderSize + i * 4 + k] = mask == 0 ? (byte)(k == 3 ? 255 : 0)
                    : (byte)(((ulong)(pixel & mask) * 255 + mask / 2) / mask);
            }
        }

        return result;
    }

    private static uint Read(ReadOnlySpan<byte> file, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(file[offset..]);
}
