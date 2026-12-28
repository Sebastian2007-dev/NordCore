using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace NordCore.Core;

/// <summary>
/// Startet Steam bei Bedarf und wartet, bis es angemeldet ist. Startet Skyrim früher, beendet es sich sofort wieder
/// und Steam öffnet stattdessen den Bethesda-Launcher, also ohne SKSE und ohne Mods.
/// </summary>
public static class SteamClient
{
    private const string Key = @"HKEY_CURRENT_USER\Software\Valve\Steam";

    // Lange genug, um sich von Hand anzumelden.
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    /// <summary>Dieses Spiel braucht Steam, und es ist noch nicht bereit.</summary>
    public static bool IsMissingFor(GameInstallation game) => game.Store == GameStore.Steam && Program is not null && !IsReady();

    private static string? Program => Registry.GetValue(Key, "SteamExe", null) is string { Length: > 0 } file && File.Exists(file) ? file : null;

    private static bool IsReady()
    {
        // Steam trägt hier seinen Prozess ein und, sobald es angemeldet ist, den Nutzer. Nach einem Absturz bleibt beides stehen.
        if (Registry.GetValue(Key + @"\ActiveProcess", "ActiveUser", 0) is not int user || user == 0
            || Registry.GetValue(Key + @"\ActiveProcess", "pid", 0) is not int id)
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById(id);
            return process.ProcessName.Equals("steam", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Liefert null, sobald Steam bereit ist, sonst eine verständliche Fehlermeldung.</summary>
    public static async Task<string?> StartAsync(CancellationToken cancel)
    {
        try
        {
            // Läuft Steam schon, bewirkt ein weiterer Start nichts.
            using var process = Process.Start(new ProcessStartInfo(Program!, "-silent") { UseShellExecute = false });
            Log.Write("Steam wird gestartet.");
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            Log.Write($"Steam nicht gestartet: {e}");
            return $"Steam konnte nicht gestartet werden: {e.Message}";
        }

        var ready = await WaitAsync(IsReady, Timeout, Interval, cancel);
        Log.Write(ready ? "Steam ist bereit." : "Steam ist nicht bereit geworden.");
        return ready ? null : "Steam ist noch nicht bereit. Melde dich dort an und klicke dann noch einmal auf „Spielen“.";
    }

    // Zweimal hintereinander bereit: Direkt nach der Anmeldung nimmt Steam manchmal noch kein Spiel an.
    internal static async Task<bool> WaitAsync(Func<bool> isReady, TimeSpan timeout, TimeSpan interval, CancellationToken cancel)
    {
        var watch = Stopwatch.StartNew();
        var before = false;
        while (watch.Elapsed < timeout)
        {
            var now = isReady();
            if (now && before)
            {
                return true;
            }

            before = now;
            await Task.Delay(interval, cancel);
        }

        return false;
    }
}
