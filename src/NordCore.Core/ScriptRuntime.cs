using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace NordCore.Core;

/// <summary>
/// NordCores eigener Teil im Spiel, eine SKSE-Erweiterung aus dem Ordner „runtime“. Sie führt die Skripte aus .skmod-Mods aus
/// und wird nur eingesetzt, wenn eine aktive Mod welche hat.
/// </summary>
public sealed class ScriptRuntime
{
    public const string FileName = "NordCore.dll";
    private const string Target = "SKSE/Plugins/" + FileName;

    private readonly string _file;
    private readonly Lazy<(SksePlugin? Plugin, string Hash)> _content;

    public ScriptRuntime(string file)
    {
        _file = file;
        _content = new(() => File.Exists(file)
            ? (SksePlugin.Read(file), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))[..12].ToLowerInvariant()) : (null, ""));
    }

    /// <summary>Die mit NordCore ausgelieferte Datei.</summary>
    public static ScriptRuntime Shipped { get; } = new(Path.Combine(AppContext.BaseDirectory, "runtime", FileName));

    /// <summary>Ob Skripte in dieser Spielversion laufen. Der Spielteil gibt selbst an, welche er kennt.</summary>
    public bool Fits(Version? game) => _content.Value.Plugin is { } plugin && (game is null || plugin.Fits(game));

    // Der Hash gehört zur Kennung, damit eine neue Ausgabe die alte im Spielordner ersetzt.
    internal DeployFile ToDeploy() => new(Target, $"nordcore-runtime-{_content.Value.Hash}", _file);

    internal sealed record ScriptState(
        [property: JsonPropertyName("id")] string Id, [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("state")] string State, [property: JsonPropertyName("error")] string? Error);

    /// <param name="Mods">State ist „ready“, „running“ oder „failed“.</param>
    internal sealed record Status(
        [property: JsonPropertyName("problem")] string? Problem, [property: JsonPropertyName("mods")] List<ScriptState> Mods);

    /// <summary>Was der Spielteil beim letzten Spiel festgehalten hat. Null, wenn er nicht lief.</summary>
    internal static Status? ReadStatus(string skseFolder, DateTime startedUtc)
    {
        var file = Path.Combine(skseFolder, "NordCore.json");
        try
        {
            // Die Zeit einer Datei kann etwas ungenauer sein als die des Prozesses.
            return File.Exists(file) && File.GetLastWriteTimeUtc(file) >= startedUtc.AddSeconds(-2)
                && JsonFile.Read<Status>(file) is { Mods: not null } status ? status : null;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Log.Write($"Stand des Spielteils nicht lesbar: {e.Message}");
            return null;
        }
    }
}
