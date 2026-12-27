using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;

namespace NordCore.Core;

/// <summary>
/// Was eine SKSE-Erweiterung über sich selbst angibt. Gelesen wird nur die Datei, ihr Code läuft dabei nie.
/// Aufbau und Regeln stehen in SKSEs PluginAPI.h und PluginManager.cpp.
/// </summary>
public sealed record SksePlugin(string Name, bool Is64Bit, bool IsForSe, SksePlugin.VersionData? Data, uint Built, bool MentionsAddressLibrary)
{
    private const uint UsesAddressLibrary = 1;
    private const uint UsesSignatures = 2;
    private const uint UsesNewStructs = 4;
    private const uint UsesNoStructs = 1;
    private const uint UsesNewAddressFormat = 2;

    private static readonly Version FirstAe = new(1, 6);

    public sealed record VersionData(string Name, uint IndependenceEx, uint Independence, IReadOnlyList<uint> Games);

    public bool NeedsAddressLibrary => MentionsAddressLibrary || (Data is { } data && (data.Independence & UsesAddressLibrary) != 0);

    /// <summary>Liest eine DLL. Null, wenn sie nicht lesbar oder gar keine SKSE-Erweiterung ist.</summary>
    public static SksePlugin? Read(string file)
    {
        try
        {
            return Read(File.ReadAllBytes(file), Path.GetFileName(file));
        }
        catch (Exception e) when (e is BadImageFormatException or IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            Log.Write($"SKSE-Erweiterung nicht lesbar: {file}: {e.Message}");
            return null;
        }
    }

    private static SksePlugin? Read(byte[] bytes, string name)
    {
        using var pe = new PEReader(new MemoryStream(bytes));
        var exports = ReadExports(pe);
        var forSe = exports.ContainsKey("SKSEPlugin_Query");
        var data = exports.TryGetValue("SKSEPlugin_Version", out var address) ? ReadData(pe.GetSectionData(address).GetReader()) : null;
        return !forSe && data is null && !exports.ContainsKey("SKSEPlugin_Load") ? null : new SksePlugin(
            name, pe.PEHeaders.CoffHeader.Machine == Machine.Amd64, forSe, data,
            (uint)pe.PEHeaders.CoffHeader.TimeDateStamp, MentionsLibrary(bytes));
    }

    /// <summary>Ob SKSE die Erweiterung in dieser Spielversion lädt, sofern die Address Library da ist.</summary>
    public bool Fits(Version game)
    {
        if (!Is64Bit)
        {
            return false;
        }

        if (game < FirstAe)
        {
            return IsForSe;
        }

        if (Data is not { Name.Length: > 0 } data || (data.Independence & ~(UsesAddressLibrary | UsesSignatures | UsesNewStructs)) != 0)
        {
            return false;
        }

        var independent = (data.Independence & (UsesAddressLibrary | UsesSignatures)) != 0;
        // Seit 1.7.99 hat die Address Library ein neues Format. Nur wer es kennt oder nach dem 26.05.2025 gebaut ist, kann es lesen.
        if (game >= new Version(1, 7, 99) && (data.Independence & UsesAddressLibrary) != 0
            && (data.IndependenceEx & UsesNewAddressFormat) == 0 && Built is >= 520128000 and < 1748217600)
        {
            independent = false;
        }

        if (independent)
        {
            return game < new Version(1, 6, 629) || (data.Independence & UsesNewStructs) != 0 || (data.IndependenceEx & UsesNoStructs) != 0;
        }

        var packed = ((uint)game.Major << 24) | ((uint)game.Minor << 16) | ((uint)game.Build << 4);
        // Die letzten vier Bits nennen nur den Laden, etwa GOG.
        return data.Games.Any(known => (known & ~0xFu) == packed);
    }

    private static Dictionary<string, int> ReadExports(PEReader pe)
    {
        var exports = new Dictionary<string, int>(StringComparer.Ordinal);
        if (pe.PEHeaders.PEHeader?.ExportTableDirectory is not { RelativeVirtualAddress: > 0 } directory)
        {
            return exports;
        }

        var table = pe.GetSectionData(directory.RelativeVirtualAddress).GetReader();
        table.Offset = 24;
        var count = table.ReadUInt32();
        var addresses = pe.GetSectionData(table.ReadInt32());
        var names = pe.GetSectionData(table.ReadInt32()).GetReader();
        var ordinals = pe.GetSectionData(table.ReadInt32()).GetReader();
        for (var i = 0u; i < count; i++)
        {
            var name = ReadText(pe.GetSectionData(names.ReadInt32()).GetReader(), 512);
            var address = addresses.GetReader();
            address.Offset = ordinals.ReadUInt16() * 4;
            exports[name] = address.ReadInt32();
        }

        return exports;
    }

    private static VersionData? ReadData(BlobReader reader)
    {
        var format = reader.ReadUInt32();
        reader.Offset = 8;
        var name = ReadText(reader, 256);
        reader.Offset = 772;
        var independenceEx = reader.ReadUInt32();
        var independence = reader.ReadUInt32();
        var games = new List<uint>();
        for (var i = 0; i < 16 && reader.ReadUInt32() is var game and not 0; i++)
        {
            games.Add(game);
        }

        return format == 0 ? null : new VersionData(name, independenceEx, independence, games);
    }

    private static string ReadText(BlobReader reader, int limit)
    {
        var bytes = reader.ReadBytes(Math.Min(limit, reader.RemainingBytes));
        var end = Array.IndexOf(bytes, (byte)0);
        return Encoding.Latin1.GetString(bytes, 0, end < 0 ? bytes.Length : end);
    }

    // Ältere Erweiterungen geben es nicht an, der Dateiname der Address Library steht aber in ihnen.
    private static bool MentionsLibrary(byte[] bytes) =>
        new[] { "Plugins/version", @"Plugins\version" }.Any(text =>
            bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0 || bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(text)) >= 0);
}
