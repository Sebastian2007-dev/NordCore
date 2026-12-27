using System.Diagnostics;

namespace NordCore.Core;

public enum GameStore
{
    Unknown,
    Steam,
    Gog,
}

/// <summary>Modder unterscheiden die Ausgaben nach der Programmversion, nicht nach dem gekauften Anniversary-Upgrade.</summary>
public enum GameEdition
{
    Special,
    Anniversary,
}

/// <summary>Eine geprüfte Skyrim-Installation. Version ist null, wenn die EXE keine enthält.</summary>
public sealed record GameInstallation(string Folder, GameStore Store, Version? Version)
{
    public const string ExecutableName = "SkyrimSE.exe";
    public const string LegendaryExecutableName = "TESV.exe";

    // Mit 1.6 erschien im November 2021 die Anniversary Edition. SKSE-Mods für ältere Versionen laufen dort nicht.
    private static readonly Version FirstAnniversary = new(1, 6);

    /// <summary>null, wenn die Version unbekannt ist.</summary>
    public GameEdition? Edition =>
        Version is null ? null : Version >= FirstAnniversary ? GameEdition.Anniversary : GameEdition.Special;

    /// <summary>Prüft einen Ordner. Liefert entweder eine Installation oder eine verständliche Fehlermeldung.</summary>
    public static GameInstallation? Inspect(string folder, out string? error)
    {
        var exe = Path.Combine(folder, ExecutableName);
        if (!File.Exists(exe))
        {
            if (IsLegendary(folder))
            {
                error = "Das ist Skyrim Legendary Edition (LE) von 2011. NordCore unterstützt nur Special Edition (SE) und Anniversary Edition (AE).";
                return null;
            }

            error = $"In diesem Ordner fehlt {ExecutableName}: {folder}";
            return null;
        }

        if (!File.Exists(Path.Combine(folder, "Data", "Skyrim.esm")))
        {
            error = $"Die Installation ist unvollständig, Data\\Skyrim.esm fehlt: {folder}";
            return null;
        }

        error = null;
        return new GameInstallation(Path.GetFullPath(folder), DetectStore(folder), ReadVersion(exe));
    }

    /// <summary>Erkennt das ursprüngliche 32-Bit-Skyrim, das andere Mods braucht als SE und AE.</summary>
    public static bool IsLegendary(string folder) => File.Exists(Path.Combine(folder, LegendaryExecutableName));

    private static GameStore DetectStore(string folder)
    {
        if (File.Exists(Path.Combine(folder, "Galaxy64.dll"))
            || Directory.EnumerateFiles(folder, "goggame-*.info").Any())
        {
            return GameStore.Gog;
        }

        return File.Exists(Path.Combine(folder, "steam_api64.dll")) ? GameStore.Steam : GameStore.Unknown;
    }

    private static Version? ReadVersion(string exe)
    {
        var info = FileVersionInfo.GetVersionInfo(exe);
        return info.FileVersion is null
            ? null
            : new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
    }
}
