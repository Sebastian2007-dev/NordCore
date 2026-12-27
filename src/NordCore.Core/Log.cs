namespace NordCore.Core;

/// <summary>Einfaches Textprotokoll. Ein Schreibfehler darf die Anwendung nicht stören.</summary>
public static class Log
{
    public static string CurrentFile { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NordCore", "nordcore.log");

    public static void Write(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CurrentFile)!);
            File.AppendAllText(CurrentFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
