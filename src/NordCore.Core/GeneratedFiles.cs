using System.Security.Cryptography;
using System.Text;

namespace NordCore.Core;

/// <summary>
/// Von einem Werkzeug erzeugte Dateien, je Profil getrennt. Sie gelten nur für genau den Stand, aus dem sie
/// entstanden sind, und lassen sich jederzeit neu bauen.
/// </summary>
/// <param name="name">Unterscheidet die Dateien im Spielordner von denen anderer Werkzeuge.</param>
internal sealed class GeneratedFiles(string root, string name)
{
    // Missing: was das Werkzeug nicht bauen konnte.
    private sealed record Result(string Fingerprint, List<string> Files, List<string> Missing);

    public static string Fingerprint(IEnumerable<string> parts) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', parts))))[..16];

    /// <summary>Liefert null, wenn erst gebaut werden muss.</summary>
    public IReadOnlyList<DeployFile>? Find(string profile, string fingerprint) =>
        Load(profile, fingerprint) is { } result
            ? result.Files.Select(file => new DeployFile(
                file, $"{name}-{result.Fingerprint}", Path.Combine(root, profile, "files", file))).ToList()
            : null;

    public IReadOnlyList<string> MissingIn(string profile, string fingerprint) => Load(profile, fingerprint)?.Missing ?? [];

    /// <param name="build">Bekommt einen leeren Arbeitsordner und den Ausgabeordner, liefert das Ausgelassene.</param>
    public void Build(string profile, string fingerprint, Func<string, string, List<string>> build)
    {
        var work = Path.Combine(root, ".work");
        ModLibrary.TryDelete(work);
        try
        {
            var output = Directory.CreateDirectory(Path.Combine(work, "output")).FullName;
            var missing = build(work, output);
            Keep(profile, work, output, new Result(fingerprint, [], missing));
        }
        finally
        {
            ModLibrary.TryDelete(work);
        }
    }

    private void Keep(string profile, string work, string output, Result result)
    {
        foreach (var file in Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories))
        {
            var path = SafePath.Normalize(Path.GetRelativePath(output, file));
            // Protokolle und Merkzettel der Werkzeuge gehören nicht ins Spiel.
            if (path.Contains('/') && !path.StartsWith("Pandora_Engine/", StringComparison.OrdinalIgnoreCase) && ModAnalysis.IsAllowed(path))
            {
                result.Files.Add(path);
            }
        }

        var folder = Path.Combine(root, profile);
        var next = Directory.CreateDirectory(Path.Combine(work, "result")).FullName;
        Directory.Move(output, Path.Combine(next, "files"));
        JsonFile.Write(Path.Combine(next, "result.json"), result);
        if (Directory.Exists(folder))
        {
            Directory.Move(folder, Path.Combine(work, "old"));
        }

        Directory.Move(next, folder);
        Log.Write($"Gebaut ({name}): {result.Files.Count} Dateien, ausgelassen: {result.Missing.Count}");
    }

    private Result? Load(string profile, string fingerprint)
    {
        try
        {
            var result = JsonFile.Read<Result>(Path.Combine(root, profile, "result.json"));
            if (result is not { Files: not null, Missing: not null } || result.Fingerprint != fingerprint)
            {
                return null;
            }

            result.Files.ForEach(file => SafePath.Normalize(file));
            return result.Files.All(file => File.Exists(Path.Combine(root, profile, "files", file))) ? result : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Alles hier lässt sich neu erzeugen.
            Log.Write($"Erzeugte Dateien nicht lesbar: {e.Message}");
            return null;
        }
    }
}
