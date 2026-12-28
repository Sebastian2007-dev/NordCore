using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace NordCore.Core;

/// <summary>Bewahrt den Nexus-Schlüssel auf, verschlüsselt für dieses Windows-Konto. Er steht nie im Protokoll.</summary>
public sealed class NexusAccount(string file)
{
    private string? _key;

    public string? Key
    {
        get
        {
            try
            {
                return _key ??= File.Exists(file) ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser)) : null;
            }
            catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException)
            {
                Log.Write($"Nexus-Schlüssel nicht lesbar: {e.Message}");
                return null;
            }
        }
    }

    public void Save(string key)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));
        _key = key;
    }

    public void Forget()
    {
        File.Delete(file);
        _key = null;
    }
}

/// <summary>Legt fest, welches Programm Windows bei Download-Knöpfen von Nexus öffnet. Das gilt nur für dieses Windows-Konto.</summary>
public sealed class NexusHandler(string program, string root = @"Software\Classes\nxm")
{
    private const string CommandPath = @"\shell\open\command";
    private const string PreviousName = "NordCorePrevious";

    private string Command => $"\"{program}\" \"%1\"";

    private string? Current => Read(root + CommandPath, null);

    public bool IsActive => Command.Equals(Current, StringComparison.OrdinalIgnoreCase);

    /// <summary>Das Programm, das bisher zuständig ist, etwa Vortex.</summary>
    public string? Other => !IsActive && Current is { Length: > 0 } command
        ? Path.GetFileNameWithoutExtension(command.TrimStart('"').Split('"')[0]) : null;

    /// <summary>Übernimmt die Knöpfe und merkt sich, wer vorher zuständig war.</summary>
    public void Activate()
    {
        var previous = Current;
        using var key = Registry.CurrentUser.CreateSubKey(root);
        if (!IsActive && previous is not null)
        {
            key.SetValue(PreviousName, previous);
        }

        key.SetValue("", "URL:nxm");
        key.SetValue("URL Protocol", "");
        using var command = Registry.CurrentUser.CreateSubKey(root + CommandPath);
        command.SetValue("", Command);
        Log.Write("Nexus-Downloads öffnen jetzt NordCore.");
    }

    /// <summary>Gibt die Knöpfe an das vorige Programm zurück.</summary>
    public void Deactivate()
    {
        if (!IsActive)
        {
            return;
        }

        if (Read(root, PreviousName) is { } previous)
        {
            using var command = Registry.CurrentUser.CreateSubKey(root + CommandPath);
            command.SetValue("", previous);
            using var key = Registry.CurrentUser.CreateSubKey(root);
            key.DeleteValue(PreviousName, throwOnMissingValue: false);
        }
        else
        {
            Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);
        }

        Log.Write("Nexus-Downloads öffnen nicht mehr NordCore.");
    }

    private static string? Read(string path, string? name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(name) as string;
    }
}
