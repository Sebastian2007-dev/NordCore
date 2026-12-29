using System.ComponentModel;
using System.Diagnostics;

namespace NordCore.Core;

/// <summary>Startet Skyrim und erkennt laufende Spielprozesse.</summary>
public static class GameLauncher
{
    public static bool IsGameRunning() => IsRunning("SkyrimSE");

    public static IReadOnlyCollection<int> GameProcessIds()
    {
        var processes = Process.GetProcessesByName("SkyrimSE");
        var ids = processes.Select(process => process.Id).ToList();
        Array.ForEach(processes, process => process.Dispose());
        return ids;
    }

    /// <summary>Startzeit des laufenden Spiels, auch wenn NordCore es nicht selbst gestartet hat.</summary>
    public static DateTime? GameStartedUtc()
    {
        var processes = Process.GetProcessesByName("SkyrimSE");
        try
        {
            return processes.Length == 0 ? null : processes[0].StartTime.ToUniversalTime();
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return null;
        }
        finally
        {
            Array.ForEach(processes, process => process.Dispose());
        }
    }

    public static bool IsLauncherOpen() => IsRunning("SkyrimSELauncher");

    /// <summary>Liefert null bei Erfolg, sonst eine verständliche Fehlermeldung.</summary>
    /// <param name="runtime">Der eigene Spielteil, wenn NordCore ihn ohne SKSE ins Spiel bringen soll.</param>
    public static string? Start(GameInstallation game, bool withSkse = false, string? runtime = null)
    {
        // Der Ordner kann sich seit der Erkennung geändert haben.
        if (GameInstallation.Inspect(game.Folder, out var error) is null)
        {
            return error;
        }

        var startInfo = CreateStartInfo(
            game,
            steamRunning: IsRunning("steam"),
            hasSettings: GraphicsSettings.Exist(GraphicsSettings.SettingsFolder(game.Store)),
            withSkse, runtime);
        if (startInfo.Environment.ContainsKey(RuntimeStarter.Marker))
        {
            return RuntimeStarter.Start(startInfo, runtime!);
        }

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
    /// weil die Steam-Version ohne Steam nicht läuft. Fehlen die INI-Dateien des Spiels,
    /// legt der Bethesda-Launcher sie an. Vorher bringt SteamClient Steam in Gang, dann ist das nur noch der Ersatzweg.
    /// </summary>
    public static ProcessStartInfo CreateStartInfo(GameInstallation game, bool steamRunning, bool hasSettings, bool withSkse = false, string? runtime = null)
    {
        withSkse &= hasSettings;
        var withRuntime = hasSettings && !withSkse && runtime is not null;
        if (game.Store == GameStore.Steam && !withSkse && !withRuntime && (!steamRunning || !hasSettings))
        {
            return new ProcessStartInfo($"steam://rungameid/{GameScanner.SteamAppId}") { UseShellExecute = true };
        }

        var startInfo = new ProcessStartInfo(
            Path.Combine(game.Folder, withSkse ? Skse.LoaderName : hasSettings ? GameInstallation.ExecutableName : "SkyrimSELauncher.exe"))
        {
            WorkingDirectory = game.Folder,
            UseShellExecute = false,
            CreateNoWindow = withSkse,
        };
        if (game.Store == GameStore.Steam)
        {
            // Ohne App-ID beendet sich das Spiel und Steam öffnet stattdessen den Bethesda-Launcher.
            startInfo.Environment["SteamAppId"] = GameScanner.SteamAppId;
            startInfo.Environment["SteamGameId"] = GameScanner.SteamAppId;
        }

        if (withRuntime)
        {
            startInfo.Environment[RuntimeStarter.Marker] = "1";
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
