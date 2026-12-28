namespace NordCore.Core;

/// <summary>Alles, was mit Nexus Mods zu tun hat. Davon gibt es in der Anwendung genau eines.</summary>
public sealed record NexusService(NexusAccount Account, NexusClient Client, NexusDownloads Downloads, NexusUpdates Updates, NexusHandler Handler)
{
    /// <param name="program">Dieses Programm öffnet Windows, wenn NordCore die Download-Knöpfe übernimmt.</param>
    public static NexusService Open(string program)
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NordCore");
        return Open(data, Skse.DownloadFolder, new NexusHandler(program));
    }

    internal static NexusService Open(string data, string downloadFolder, NexusHandler handler)
    {
        var account = new NexusAccount(Path.Combine(data, "nexus.key"));
        var client = new NexusClient(() => account.Key);
        var downloads = new NexusDownloads(client, downloadFolder, Path.Combine(data, "downloads.json"));
        return new NexusService(account, client, downloads, new NexusUpdates(client, downloads, Path.Combine(data, "updates.json")), handler);
    }
}
