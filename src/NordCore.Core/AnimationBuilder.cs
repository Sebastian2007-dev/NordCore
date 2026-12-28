using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>
/// Lässt Pandora die Änderungen von Nemesis- und Pandora-Mods einbauen. Mods für FNIS übernimmt danach <see cref="BehaviorBuilder"/>. Das Programm sieht dabei nur
/// einen nachgebauten Spielordner. Das Ergebnis bleibt je Profil liegen, bis sich die Animationen ändern.
/// </summary>
public sealed class AnimationBuilder(string root, IAnimationTool tool)
{
    private static readonly Regex Source = new(@"^(nemesis_engine|pandora_engine)/mod/(?<mod>[^/]+)/info\.(ini|xml)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly GeneratedFiles _store = new(root, "animations");

    public IAnimationTool Tool { get; } = tool;

    public static bool IsNeededBy(IEnumerable<string> targets) => targets.Any(target => Source.IsMatch(target));

    /// <summary>Das fertige Ergebnis für genau diese Dateien oder null, wenn erst gebaut werden muss.</summary>
    internal IReadOnlyList<DeployFile>? Find(string profile, IEnumerable<DeployFile> files) => _store.Find(profile, Fingerprint(files));

    /// <param name="files">Alle Dateien der aktiven Mods, die wichtigste Mod zuletzt.</param>
    /// <exception cref="InvalidDataException">Der Bau ist fehlgeschlagen. Ein früheres Ergebnis bleibt dann erhalten.</exception>
    internal void Build(string profile, IReadOnlyCollection<DeployFile> files, CancellationToken cancel = default)
    {
        if (!Tool.IsInstalled)
        {
            throw new InvalidDataException("Eine aktive Mod ändert Skyrims Bewegungsabläufe. Richte dafür unter „Werkzeuge“ Pandora ein.");
        }

        _store.Build(profile, Fingerprint(files), (work, output) =>
        {
            var game = Path.Combine(work, "game");
            Directory.CreateDirectory(Path.Combine(game, "Data"));
            // Pandora erkennt den Spielordner nur am Namen dieser Datei.
            File.Create(Path.Combine(game, "SkyrimSE.exe")).Dispose();
            foreach (var file in Relevant(files))
            {
                ModDeployer.Place(file.Source, Path.Combine(game, "Data", file.Target));
            }

            var mods = Names(files);
            if (mods.Count > 0)
            {
                JsonFile.Write(Path.Combine(output, "Pandora_Engine", "ActiveMods.json"),
                    mods.Select((code, index) => new { code, active = true, priority = index + 1 }));
            }

            Tool.Run(game, output, cancel);
            Check(output, mods);
            return [];
        });
    }

    // Pandora endet auch nach einem Fehlschlag ganz normal. Erst sein Protokoll zeigt, was es übernommen hat.
    private static void Check(string output, List<string> mods)
    {
        var file = Path.Combine(output, "Engine.log");
        var log = File.Exists(file) ? File.ReadAllText(file) : "";
        var used = Regex.Matches(log, @"Pandora Mod \d+ : ").Count;
        if (used == 0 || (mods.Count > 0 && used == 1) || !File.Exists(Path.Combine(output, "meshes", "animationdatasinglefile.txt")))
        {
            Log.Write($"Pandora war nicht erfolgreich. Sein Protokoll:\n{log}");
            throw new InvalidDataException("Pandora konnte die Animationen nicht bauen. Einzelheiten stehen im Protokoll von NordCore.");
        }

        if (log.Contains("FAILED") || log.Contains("ERROR"))
        {
            Log.Write($"Pandora meldet Auffälligkeiten:\n{log}");
        }
    }

    private string Fingerprint(IEnumerable<DeployFile> files) =>
        GeneratedFiles.Fingerprint(Relevant(files).Select(file => $"{file.Target}|{file.ModId}").Prepend(Tool.Version));

    private static IEnumerable<DeployFile> Relevant(IEnumerable<DeployFile> files) => files.Where(file =>
        file.Target.StartsWith("nemesis_engine/", StringComparison.OrdinalIgnoreCase)
        || file.Target.StartsWith("pandora_engine/", StringComparison.OrdinalIgnoreCase)
        || (file.Target.StartsWith("meshes/", StringComparison.OrdinalIgnoreCase)
            && Path.GetExtension(file.Target).ToLowerInvariant() is ".hkx" or ".txt" && !BehaviorBuilder.IsList(file.Target)));

    // Bei gleichem Namen zählt der Platz der wichtigsten Mod.
    private static List<string> Names(IEnumerable<DeployFile> files) => files
        .Select(file => Source.Match(file.Target).Groups["mod"]).Where(match => match.Success).Select(match => match.Value)
        .Reverse().Distinct(StringComparer.OrdinalIgnoreCase).Reverse().ToList();
}
