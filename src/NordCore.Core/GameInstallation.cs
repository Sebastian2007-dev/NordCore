using System.Diagnostics;

namespace NordCore.Core;

public enum GameStore
{
    Unknown,
    Steam,
    Gog,
}

/// <summary>Eine geprüfte Skyrim-Installation. Version ist null, wenn die EXE keine enthält.</summary>
public sealed record GameInstallation(string Folder, GameStore Store, Version? Version)
{
    public const string ExecutableName = "SkyrimSE.exe";

    /// <summary>Prüft einen Ordner. Liefert entweder eine Installation oder eine verständliche Fehlermeldung.</summary>
    public static GameInstallation? Inspect(string folder, out string? error)
    {
        var exe = Path.Combine(folder, ExecutableName);
        if (!File.Exists(exe))
        {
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
