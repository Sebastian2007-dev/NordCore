namespace NordCore.Core;

/// <summary>CRC-32, wie es ZIP, 7z und RAR verwenden. Startwert ist uint.MaxValue, das Ergebnis wird am Ende invertiert.</summary>
internal static class Crc32
{
    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(index =>
    {
        var value = (uint)index;
        for (var bit = 0; bit < 8; bit++)
        {
            value = (value & 1) != 0 ? 0xEDB88320 ^ (value >> 1) : value >> 1;
        }

        return value;
    }).ToArray();

    public static uint Append(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var item in data)
        {
            crc = Table[(byte)(crc ^ item)] ^ (crc >> 8);
        }

        return crc;
    }
}
