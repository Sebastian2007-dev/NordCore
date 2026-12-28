using System.Text.Json;

namespace NordCore.Core;

/// <summary>Persönliche Einstellungen, gespeichert als JSON.</summary>
public sealed record AppSettings
{
    public static string DefaultFile { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NordCore", "settings.json");

    public string? GameFolder { get; init; }

    public bool MuteGame { get; init; }

    /// <summary>Wechselt gleich nach dem Anlegen in das neue Profil.</summary>
    public bool ActivateNewProfiles { get; init; } = true;

    /// <summary>Fehlende oder beschädigte Dateien ergeben Standardwerte; das Spiel wird dann neu gesucht.</summary>
    public static AppSettings Load(string file)
    {
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file)) ?? new AppSettings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this));
        File.Move(temp, file, overwrite: true);
    }
}
