using System.ComponentModel;
using System.Diagnostics;

namespace NordCore.Core;

/// <summary>Startet Skyrim und erkennt laufende Spielprozesse.</summary>
public static class GameLauncher
{
    public static bool IsGameRunning() => IsRunning("SkyrimSE");

    public static bool IsLauncherOpen() => IsRunning("SkyrimSELauncher");

    /// <summary>Liefert null bei Erfolg, sonst eine verständliche Fehlermeldung.</summary>
    public static string? Start(GameInstallation game)
    {
        // Der Ordner kann sich seit der Erkennung geändert haben.
        if (GameInstallation.Inspect(game.Folder, out var error) is null)
        {
            return error;
        }

        var startInfo = CreateStartInfo(game, steamRunning: IsRunning("steam"));
        try
        {
            using var process = Process.Start(startInfo);
            Log.Write($"Start angefordert: {startInfo.FileName}");
            return null;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            Log.Write($"Start fehlgeschlagen: {startInfo.FileName}: {e}");
            return $"Skyrim konnte nicht gestartet werden: {e.Message}";
        }
    }

    /// <summary>
    /// Direktstart, außer Steam läuft noch nicht: Dann muss Steam das Spiel starten,
    /// weil die Steam-Version ohne Steam nicht läuft.
    /// </summary>
    public static ProcessStartInfo CreateStartInfo(GameInstallation game, bool steamRunning)
    {
        if (game.Store == GameStore.Steam && !steamRunning)
        {
            return new ProcessStartInfo($"steam://rungameid/{GameScanner.SteamAppId}") { UseShellExecute = true };
        }

        var startInfo = new ProcessStartInfo(Path.Combine(game.Folder, GameInstallation.ExecutableName))
        {
            WorkingDirectory = game.Folder,
            UseShellExecute = false,
        };
        if (game.Store == GameStore.Steam)
        {
            // Ohne App-ID beendet sich das Spiel und Steam öffnet stattdessen den Bethesda-Launcher.
            startInfo.Environment["SteamAppId"] = GameScanner.SteamAppId;
            startInfo.Environment["SteamGameId"] = GameScanner.SteamAppId;
        }

        return startInfo;
    }

    private static bool IsRunning(string name)
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes)
        {
            process.Dispose();
        }

        return processes.Length > 0;
    }
}
