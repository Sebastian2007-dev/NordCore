using System.ComponentModel;
using System.Diagnostics;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Öffnet Seiten im Browser des Nutzers.</summary>
internal static class WebPage
{
    /// <returns>Eine Meldung, falls es nicht ging.</returns>
    public static string? Open(string address)
    {
        try
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();
            return null;
        }
        catch (Win32Exception e)
        {
            Log.Write($"Browser nicht geöffnet: {e.Message}");
            return $"Der Browser ließ sich nicht öffnen. Die Adresse lautet: {address}";
        }
    }
}

/// <summary>Holt eine bestimmte Datei von Nexus: mit Premium direkt, sonst über ihre Seite.</summary>
internal static class NexusFetch
{
    /// <returns>Was jetzt passiert oder warum es nicht ging.</returns>
    public static async Task<string> Start(NexusService nexus, int modId, int fileId)
    {
        try
        {
            if (nexus.Account.Key is not null && (await nexus.Client.Validate()).IsPremium)
            {
                _ = nexus.Downloads.Add(new NexusLink(modId, fileId, null, null));
                return "Der Download läuft. Du findest ihn unter „Downloads“.";
            }
        }
        catch (System.IO.IOException e)
        {
            // Die Seite hilft auch dann weiter.
            Log.Write($"Nexus-Konto nicht geprüft: {e.Message}");
        }

        return WebPage.Open(NexusLink.PageOf(modId, fileId))
            ?? (nexus is { Account.Key: not null, Handler.IsActive: true }
                ? "Klicke auf der Nexus-Seite auf „Slow Download“, dann lädt NordCore die Datei."
                : "Damit NordCore Downloads von Nexus annimmt, melde dich zuerst unter „Optionen“ bei Nexus an und schalte dort die Nexus-Downloads ein.");
    }
}
