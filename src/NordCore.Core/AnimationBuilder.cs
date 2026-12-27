using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>
/// Lässt aus den Animationsmods eines Profils neue Verhaltensdateien erzeugen. Das Programm sieht dabei nur
/// einen nachgebauten Spielordner. Das Ergebnis bleibt je Profil liegen, bis sich die Animationen ändern.
/// </summary>
public sealed class AnimationBuilder(string root, IAnimationTool tool)
{
    // Drei Formate: Listen für FNIS, Änderungen für Nemesis und die eigenen von Pandora.
    private static readonly Regex Source = new(
        @"^(meshes/.+/animations/(?<list>[^/]+)/FNIS_[^/]+_List\.txt"
        + @"|(nemesis_engine|pandora_engine)/mod/(?<mod>[^/]+)/info\.(ini|xml))$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Missing: Animationen, die Pandora nicht einbauen konnte.
    private sealed record Result(string Fingerprint, List<string> Files, List<string> Missing);

    public IAnimationTool Tool { get; } = tool;

    public static bool IsNeededBy(IEnumerable<string> targets) => targets.Any(target => Source.IsMatch(target));

    /// <summary>Das fertige Ergebnis für genau diese Dateien oder null, wenn erst gebaut werden muss.</summary>
    internal IReadOnlyList<DeployFile>? Find(string profile, IReadOnlyCollection<DeployFile> files) =>
        Load(profile, files) is { } result
            ? result.Files.Select(file => new DeployFile(
                file, $"animations-{result.Fingerprint}", Path.Combine(root, profile, "files", file))).ToList()
            : null;

    /// <summary>Namen der Animationen, die beim letzten Bau nicht übernommen wurden.</summary>
    internal IReadOnlyList<string> MissingIn(string profile, IReadOnlyCollection<DeployFile> files) =>
        Load(profile, files)?.Missing ?? [];

    /// <param name="files">Alle Dateien der aktiven Mods, die wichtigste Mod zuletzt.</param>
    /// <exception cref="InvalidDataException">Der Bau ist fehlgeschlagen. Ein früheres Ergebnis bleibt dann erhalten.</exception>
    internal void Build(string profile, IReadOnlyCollection<DeployFile> files, CancellationToken cancel = default)
    {
        if (!Tool.IsInstalled)
        {
            throw new InvalidDataException("Eine aktive Mod bringt eigene Animationen mit. Richte dafür unter Mods Pandora ein.");
        }

        var work = Path.Combine(root, ".work");
        ModLibrary.TryDelete(work);
        try
        {
            var game = Path.Combine(work, "game");
            var output = Directory.CreateDirectory(Path.Combine(work, "output")).FullName;
            Directory.CreateDirectory(Path.Combine(game, "Data"));
            // Pandora erkennt den Spielordner nur am Namen dieser Datei.
            File.Create(Path.Combine(game, "SkyrimSE.exe")).Dispose();
            foreach (var file in Relevant(files))
            {
                ModDeployer.Place(file.Source, Path.Combine(game, "Data", file.Target));
            }

            var mods = Names(files, "mod");
            if (mods.Count > 0)
            {
                JsonFile.Write(Path.Combine(output, "Pandora_Engine", "ActiveMods.json"),
                    mods.Select((code, index) => new { code, active = true, priority = index + 1 }));
            }

            Tool.Run(game, output, cancel);
            var missing = Check(output, mods, Names(files, "list"));
            Keep(profile, output, new Result(Fingerprint(files), [], missing));
        }
        finally
        {
            ModLibrary.TryDelete(work);
        }
    }

    // Pandora endet auch nach einem Fehlschlag ganz normal. Erst sein Protokoll zeigt, was es übernommen hat.
    private static List<string> Check(string output, List<string> mods, List<string> lists)
    {
        var file = Path.Combine(output, "Engine.log");
        var log = File.Exists(file) ? File.ReadAllText(file) : "";
        var used = Regex.Matches(log, @"Pandora Mod \d+ : ").Count;
        if (used == 0 || (mods.Count > 0 && used == 1) || !File.Exists(Path.Combine(output, "meshes", "animationdatasinglefile.txt")))
        {
            Log.Write($"Pandora war nicht erfolgreich. Sein Protokoll:\n{log}");
            throw new InvalidDataException("Pandora konnte die Animationen nicht einbauen. Einzelheiten stehen im Protokoll von NordCore.");
        }

        var listed = Regex.Matches(log, @"FNIS Mod \d+ : (.+)").Select(match => match.Groups[1].Value.Trim()).ToList();
        var missing = lists.Where(name => !listed.Any(entry => entry.Contains(name, StringComparison.OrdinalIgnoreCase))).ToList();
        if (missing.Count > 0 || log.Contains("FAILED") || log.Contains("ERROR"))
        {
            Log.Write($"Pandora meldet Auffälligkeiten:\n{log}");
        }

        return missing;
    }

    private void Keep(string profile, string output, Result result)
    {
        foreach (var file in Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories))
        {
            var path = SafePath.Normalize(Path.GetRelativePath(output, file));
            // Pandoras Protokoll und Merkzettel gehören nicht ins Spiel.
            if (path.Contains('/') && !path.StartsWith("Pandora_Engine/", StringComparison.OrdinalIgnoreCase) && ModAnalysis.IsAllowed(path))
            {
                result.Files.Add(path);
            }
        }

        var folder = Path.Combine(root, profile);
        var next = Path.Combine(root, ".work", "result");
        Directory.CreateDirectory(next);
        Directory.Move(output, Path.Combine(next, "files"));
        JsonFile.Write(Path.Combine(next, "result.json"), result);
        if (Directory.Exists(folder))
        {
            Directory.Move(folder, Path.Combine(root, ".work", "old"));
        }

        Directory.Move(next, folder);
        Log.Write($"Animationen eingebaut: {result.Files.Count} Dateien, nicht übernommen: {result.Missing.Count}");
    }

    private Result? Load(string profile, IReadOnlyCollection<DeployFile> files)
    {
        try
        {
            var result = JsonFile.Read<Result>(Path.Combine(root, profile, "result.json"));
            if (result is not { Files: not null, Missing: not null } || result.Fingerprint != Fingerprint(files))
            {
                return null;
            }

            result.Files.ForEach(file => SafePath.Normalize(file));
            return result.Files.All(file => File.Exists(Path.Combine(root, profile, "files", file))) ? result : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Alles hier lässt sich neu erzeugen.
            Log.Write($"Erzeugte Animationen nicht lesbar: {e.Message}");
            return null;
        }
    }

    private string Fingerprint(IReadOnlyCollection<DeployFile> files) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Join('\n', Relevant(files).Select(file => $"{file.Target}|{file.ModId}").Prepend(Tool.Version)))))[..16];

    private static IEnumerable<DeployFile> Relevant(IEnumerable<DeployFile> files) => files.Where(file =>
        file.Target.StartsWith("nemesis_engine/", StringComparison.OrdinalIgnoreCase)
        || file.Target.StartsWith("pandora_engine/", StringComparison.OrdinalIgnoreCase)
        || (file.Target.StartsWith("meshes/", StringComparison.OrdinalIgnoreCase)
            && Path.GetExtension(file.Target).ToLowerInvariant() is ".hkx" or ".txt"));

    // Bei gleichem Namen zählt der Platz der wichtigsten Mod.
    private static List<string> Names(IEnumerable<DeployFile> files, string group) => files
        .Select(file => Source.Match(file.Target).Groups[group]).Where(match => match.Success).Select(match => match.Value)
        .Reverse().Distinct(StringComparer.OrdinalIgnoreCase).Reverse().ToList();
}
