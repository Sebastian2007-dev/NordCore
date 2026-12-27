using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NordCore.Core;

/// <summary>Baut Körper und Kleidung der aktiven Mods in der Form, die im Profil gewählt ist.</summary>
public sealed class BodyBuilder(string root, IBodyTool tool)
{
    // Eigene Gruppe mit genau den Vorlagen, die gebaut werden sollen.
    private const string GroupName = "NordCore";

    private readonly GeneratedFiles _store = new(root, "body");

    public IBodyTool Tool { get; } = tool;

    internal IReadOnlyList<DeployFile>? Find(string profile, BodyChoice choice, IReadOnlyCollection<DeployFile> files) =>
        _store.Find(profile, Fingerprint(choice, files));

    internal IReadOnlyList<string> MissingIn(string profile, BodyChoice choice, IReadOnlyCollection<DeployFile> files) =>
        _store.MissingIn(profile, Fingerprint(choice, files));

    /// <exception cref="InvalidDataException">Der Bau ist fehlgeschlagen. Ein früheres Ergebnis bleibt dann erhalten.</exception>
    internal void Build(string profile, BodyChoice choice, IReadOnlyCollection<DeployFile> files, CancellationToken cancel = default)
    {
        if (!Tool.IsInstalled)
        {
            throw new InvalidDataException("Für die gewählte Körperform fehlt BodySlide. Richte es unter Mods bei „Körperform“ ein.");
        }

        var catalog = BodyCatalog.Read(files);
        var preset = catalog.Presets.FirstOrDefault(preset => preset.Name == choice.Preset)
            ?? throw new InvalidDataException($"Die Körperform „{choice.Preset}“ gibt es nicht mehr. Wähle unter Mods eine andere.");

        _store.Build(profile, Fingerprint(choice, files), (work, output) =>
        {
            // BodySlide sucht alles neben sich. Eine Kopie hält die eigene Ablage sauber.
            var program = Path.Combine(work, "program");
            var sources = Directory.EnumerateFiles(Tool.Folder, "*", SearchOption.AllDirectories)
                .Select(file => (Target: Path.GetRelativePath(Tool.Folder, file).Replace('\\', '/'), Source: file))
                .Concat(Relevant(files).Select(file => (Target: file.Target[BodyCatalog.Folder.Length..], file.Source)));
            foreach (var group in sources.GroupBy(file => file.Target, StringComparer.OrdinalIgnoreCase))
            {
                ModDeployer.Place(group.Last().Source, Path.Combine(program, group.Key));
            }

            Configure(program, Directory.CreateDirectory(Path.Combine(work, "Data")).FullName, catalog.OutfitsOf(preset, choice));
            Tool.Run(program,
                ["--groupbuild", GroupName, "--preset", preset.Name, "--targetdir", output, "--trimorphs", "--quiet"], cancel);
            return Check(program, output);
        });
    }

    // Fehlt eine dieser Angaben, würde BodySlide in einem Fenster danach fragen.
    private static void Configure(string program, string data, IEnumerable<string> outfits)
    {
        var file = Path.Combine(program, "Config.xml");
        var config = File.Exists(file) ? XElement.Load(file) : new XElement("Config");
        config.SetElementValue("TargetGame", 4);
        config.SetElementValue("GameDataPath", data + "\\");
        config.SetElementValue("OutputDataPath", "");
        config.SetElementValue("ProjectPath", "");
        config.SetElementValue("WarnMissingGamePath", "false");
        config.SetElementValue("BSATextureScan", "false");
        config.SetElementValue("LogLevel", 3);
        config.Save(file);

        new XElement("SliderGroups", new XElement("Group", new XAttribute("name", GroupName),
            outfits.Select(outfit => new XElement("Member", new XAttribute("name", outfit)))))
            .Save(Path.Combine(Directory.CreateDirectory(Path.Combine(program, "SliderGroups")).FullName, "NordCore.xml"));
    }

    private static List<string> Check(string program, string output)
    {
        var file = Path.Combine(program, "Log_BS.txt");
        var log = File.Exists(file) ? File.ReadAllText(file) : "";
        var failed = Regex.Matches(log, "Failed to build '(.+?)': ").Select(match => match.Groups[1].Value).Distinct().ToList();
        var complete = log.Contains("command-line build sets processed successfully");
        if (!complete)
        {
            Log.Write($"BodySlide meldet Fehler. Sein Protokoll:\n{log}");
        }

        // Einzelne kaputte Kleidungsstücke dürfen fehlen, ein Abbruch ohne Meldung nicht.
        if ((!complete && failed.Count == 0) || !Directory.EnumerateFiles(output, "*.nif", SearchOption.AllDirectories).Any())
        {
            throw new InvalidDataException("BodySlide konnte die Körperform nicht bauen. Einzelheiten stehen im Protokoll von NordCore.");
        }

        return failed;
    }

    private string Fingerprint(BodyChoice choice, IReadOnlyCollection<DeployFile> files) => GeneratedFiles.Fingerprint(
        new[] { Tool.Version, choice.Preset, $"{choice.Physics}" }
            .Concat(choice.Variants.OrderBy(variant => variant.Key, StringComparer.Ordinal).Select(variant => $"{variant.Key}={variant.Value}"))
            .Concat(Relevant(files).Select(file => $"{file.Target}|{file.ModId}"))
            // Fehlende Modelle entscheiden mit, was gebaut wird.
            .Concat(files.Select(file => file.Target).Where(BodyCatalog.IsModel)));

    private static IEnumerable<DeployFile> Relevant(IEnumerable<DeployFile> files) =>
        files.Where(file => file.Target.StartsWith(BodyCatalog.Folder, StringComparison.OrdinalIgnoreCase));
}
