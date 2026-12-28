namespace NordCore.Core;

/// <summary>Wandelt Animationen und Skelette für das Skyrim von 2011 (32 Bit) in die Fassung der Special Edition (64 Bit) um.</summary>
internal static class LegacyAnimation
{
    // Die Special Edition liest nur Speicherabbilder mit 8 Byte großen Zeigern.
    public static bool IsLegacy(ReadOnlySpan<byte> start) =>
        (HavokPackfile.IsPackfile(start) && start.Length > 16 && start[16] == 4) || HavokTagfile.IsTagfile(start) || IsXml(start);

    /// <exception cref="InvalidDataException">Die Datei ist beschädigt oder enthält etwas, das NordCore nicht kennt.</exception>
    public static byte[] Convert(byte[] file) => HavokPackfile.Write(
        HavokTagfile.IsTagfile(file) ? HavokTagfile.Read(file) : IsXml(file) ? HavokTagfile.ReadXml(file) : HavokPackfile.Read(file));

    private static bool IsXml(ReadOnlySpan<byte> start) => start.StartsWith("<?xml"u8) || start.StartsWith("\uFEFF<?xml"u8);
}
