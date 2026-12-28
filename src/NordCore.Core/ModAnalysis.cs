using System.Text.RegularExpressions;
using System.Xml;

namespace NordCore.Core;

/// <summary>Eine Datei der Mod: Pfad im Archiv und Ziel unter Skyrims Data-Ordner.</summary>
public sealed record ModFile(string Source, string Target, long Size);

/// <summary>Ergebnis der Archivprüfung. Problem nennt den Grund, falls NordCore die Mod nicht importieren kann.</summary>
public sealed record ModAnalysis(
    string Name, string? Version, string? Author, string? Problem,
    IReadOnlyList<ModFile> Files, IReadOnlyList<string> Skipped, IReadOnlyList<string> Hints,
    IReadOnlyList<string>? Choices = null)
{
    private static readonly HashSet<string> DataFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "meshes", "textures", "scripts", "sound", "music", "interface", "skse", "seq", "strings", "video",
        "shadersfx", "lodsettings", "grass", "dialogueviews", "materials", "calientetools", "source",
        "nemesis_engine", "pandora_engine", "mcm", "facegen", "platform", "lightplacer", "pbrnifpatcher",
    };

    private static readonly HashSet<string> PluginTypes = new(StringComparer.OrdinalIgnoreCase) { ".esp", ".esm", ".esl" };

    private static readonly HashSet<string> ProgramTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".scr", ".bat", ".cmd", ".ps1", ".vbs", ".msi", ".lnk", ".reg",
    };

    // Werkzeuge gehören nicht als Mod in den Data-Ordner.
    private static readonly (string File, string Message)[] Tools =
    [
        ("GenerateFNISforUsers.exe", "Das ist FNIS. Seine Aufgabe übernimmt NordCore selbst, du brauchst es also nicht."),
        ("Nemesis Unlimited Behavior Engine.exe", "Das ist Nemesis. Diese Aufgabe übernimmt in NordCore Pandora, du brauchst Nemesis also nicht."),
        ("Pandora Behaviour Engine+.exe", "Das ist Pandora. NordCore richtet es selbst ein, sobald eine Mod es braucht."),
        ("BodySlide.exe", "Das ist BodySlide, ein Werkzeug und keine Mod. Aktiviere eine Körper-Mod wie CBBE, dann richtest du es unter „Werkzeuge“ ein."),
        ("BodySlide x64.exe", "Das ist BodySlide, ein Werkzeug und keine Mod. Aktiviere eine Körper-Mod wie CBBE, dann richtest du es unter „Werkzeuge“ ein."),
    ];

    public bool CanImport => Problem is null;

    /// <summary>Die Mod stellt vor dem Import Fragen. Die Dateien stehen erst danach fest.</summary>
    public bool HasInstaller { get; private init; }

    /// <summary>Angaben aus der mod.json, nur bei .skmod-Dateien.</summary>
    public SkModInfo? Package { get; init; }

    public bool NeedsSkse => Files.Select(file => file.Target).ToList() is var targets
        && (Skse.IsNeededBy(targets) || SkMod.HasScripts(targets) || Package?.NeedsSkse == true);

    /// <summary>Bringt Bewegungen für FNIS mit, die NordCore selbst einbaut.</summary>
    public bool HasAnimations => Files.Any(file => BehaviorBuilder.IsList(file.Target));

    public bool NeedsPandora => AnimationBuilder.IsNeededBy(Files.Select(file => file.Target));

    public IEnumerable<string> Plugins => Files.Select(file => file.Target).Where(IsPlugin);

    /// <summary>Plugins lädt Skyrim nur, wenn sie direkt im Data-Ordner liegen.</summary>
    public static bool IsPlugin(string target) => !target.Contains('/') && PluginTypes.Contains(Path.GetExtension(target));

    public static ModAnalysis Of(ModArchive archive)
    {
        var (name, version) = ReadFileName(Path.GetFileNameWithoutExtension(archive.FullPath));
        string? author = null;
        var paths = archive.Files.Select(file => file.Path).ToList();

        ModAnalysis Refuse(string problem) => new(name, version, author, problem, [], [], []);

        if (SkMod.Read(archive) is { } package)
        {
            return package;
        }

        if (paths.FirstOrDefault(path => FileName(path).Equals(Skse.LoaderName, StringComparison.OrdinalIgnoreCase)) is { } loader)
        {
            return OfSkse(archive, loader[..^Skse.LoaderName.Length]);
        }

        if (Enb.ReadProgram(archive) is { } enb)
        {
            return enb;
        }

        foreach (var (file, message) in Tools)
        {
            if (paths.Any(path => FileName(path).Equals(file, StringComparison.OrdinalIgnoreCase)))
            {
                return Refuse(message);
            }
        }

        if (paths.Any(FomodInstaller.IsConfig))
        {
            return new ModAnalysis(name, version, null, null, [], [], []) { HasInstaller = true };
        }

        if (paths.FirstOrDefault(path => $"/{path}".EndsWith("/fomod/info.xml", StringComparison.OrdinalIgnoreCase)) is { } info)
        {
            var details = ReadInfo(archive.Read(info));
            name = details.Name ?? name;
            version = details.Version ?? version;
            author = details.Author;
        }

        if (Enb.ReadPreset(archive, name, version, author) is { } preset)
        {
            return preset;
        }

        var roots = FindRoots(paths);
        if (roots.Count != 1)
        {
            return Refuse(roots.Count > 1
                ? $"Das Archiv enthält mehrere Varianten, zwischen denen NordCore nicht raten will: {string.Join(", ", roots)}"
                : paths.Any(path => Path.GetExtension(path).ToLowerInvariant() is ".zip" or ".7z" or ".rar" or SkMod.Extension)
                    ? "Das Archiv enthält weitere Archive. Entpacke es und importiere das passende davon."
                    : "NordCore erkennt darin keine Skyrim-Mod.");
        }

        var files = new List<ModFile>();
        var skipped = new List<string>();
        foreach (var file in archive.Files)
        {
            if (file.Path.StartsWith(roots[0], StringComparison.OrdinalIgnoreCase)
                && file.Path[roots[0].Length..] is var target && BelongsInData(target, paths, roots[0]))
            {
                files.Add(new ModFile(file.Path, target, file.Size));
            }
            else
            {
                skipped.Add(file.Path);
            }
        }

        return files.Count == 0
            ? Refuse("Das Archiv enthält keine Dateien, die NordCore installieren kann.")
            : new ModAnalysis(name, version, author, null, files, skipped, []);
    }

    // SKSE besteht aus Programmdateien neben SkyrimSE.exe und Skripten im Data-Ordner.
    private static ModAnalysis OfSkse(ModArchive archive, string root)
    {
        var files = new List<ModFile>();
        var skipped = new List<string>();
        foreach (var file in archive.Files)
        {
            var path = file.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? file.Path[root.Length..] : "";
            var target = path.StartsWith("data/scripts/", StringComparison.OrdinalIgnoreCase) && !ProgramTypes.Contains(Path.GetExtension(path))
                ? path["data/".Length..]
                : Regex.IsMatch(path, @"^skse64_(loader\.exe|steam_loader\.dll|\d+_\d+_\d+\.dll)$", RegexOptions.IgnoreCase)
                    ? Skse.GameFolderPrefix + path
                    : null;
            if (target is null)
            {
                skipped.Add(file.Path);
            }
            else
            {
                files.Add(new ModFile(file.Path, target, file.Size));
            }
        }

        return new ModAnalysis("SKSE", Skse.ReadVersion(root), null, null, files, skipped,
            ["SKSE enthält ein Programm, das Skyrim startet. Importiere es nur, wenn es von skse.silverlock.org oder der dort verlinkten Seite stammt."]);
    }

    // Der flachste Ordner, der wie Skyrims Data-Ordner aussieht. Mehrere auf gleicher Höhe sind mehrdeutig.
    internal static List<string> FindRoots(IEnumerable<string> paths)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            var parts = path.Split('/');
            for (var depth = 0; depth < parts.Length; depth++)
            {
                var isData = depth < parts.Length - 1
                    ? DataFolders.Contains(parts[depth])
                    : PluginTypes.Contains(Path.GetExtension(parts[depth]))
                        || Path.GetExtension(parts[depth]).Equals(".bsa", StringComparison.OrdinalIgnoreCase);
                if (isData)
                {
                    roots.Add(string.Concat(parts.Take(depth).Select(part => part + "/")));
                    break;
                }
            }
        }

        return roots.GroupBy(root => root.Count(c => c == '/')).MinBy(group => group.Key)?.ToList() ?? [];
    }

    private static bool BelongsInData(string target, List<string> paths, string root)
    {
        var slash = target.IndexOf('/');
        if (!IsAllowed(target) || slash < 0)
        {
            return IsAllowed(target);
        }

        // Ein unbekannter Ordner, der selbst wieder wie Data aussieht, ist eine Zusatzvariante.
        var folder = target[..slash];
        return DataFolders.Contains(folder) || FindRoots(paths
            .Where(path => path.StartsWith($"{root}{folder}/", StringComparison.OrdinalIgnoreCase))
            .Select(path => path[(root.Length + folder.Length + 1)..])).Count == 0;
    }

    /// <summary>
    /// Ein Programm, das eine SKSE-Erweiterung selbst startet. Neben ihrer DLL, die ohnehin im Spiel läuft, ist es
    /// kein zusätzliches Risiko. NordCore führt es nie aus.
    /// </summary>
    public static bool IsHelper(string target) => target.StartsWith("skse/plugins/", StringComparison.OrdinalIgnoreCase)
        && Path.GetExtension(target).Equals(".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Andere Programme, Anleitungen und Dateien außerhalb von Data werden nie übernommen.</summary>
    internal static bool IsAllowed(string target)
    {
        var type = Path.GetExtension(target).ToLowerInvariant();
        var slash = target.IndexOf('/');
        if (slash < 0)
        {
            // Lose Dateien ganz oben: alles andere sind Anleitungen und Vorschaubilder.
            return PluginTypes.Contains(type) || type is ".bsa" or ".ini";
        }

        return IsHelper(target) || !(ProgramTypes.Contains(type)
            || target[..slash].Equals("fomod", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith(Skse.GameFolderPrefix, StringComparison.OrdinalIgnoreCase)
            || (type == ".dll" && !target.StartsWith("skse/plugins/", StringComparison.OrdinalIgnoreCase)));
    }

    // Nexus benennt Dateien nach dem Muster "Name-ModId-Version-Zeitstempel", neuerdings auch
    // "Name ModId Version Datum Kennung". Sonst wird keine Version geraten.
    private static (string Name, string? Version) ReadFileName(string file)
    {
        var match = Regex.Match(file, @"^(?<name>.+?)-\d+-(?<version>[\w.-]+)-\d{10}(\s*\(\d+\))?$");
        if (!match.Success)
        {
            match = Regex.Match(file, @"^(?<name>.+) \d+ (?<version>\S+) \d{4}-\d\d-\d\dT\d\d-\d\dZ \w+(\s*\(\d+\))?$");
        }

        return match.Success
            ? (match.Groups["name"].Value.Replace('_', ' ').Trim(), match.Groups["version"].Value.Replace('-', '.'))
            : (file.Replace('_', ' ').Trim(), null);
    }

    internal static (string? Name, string? Version, string? Author) ReadInfo(byte[]? content)
    {
        if (content is null)
        {
            return default;
        }

        try
        {
            var root = FomodInstaller.LoadXml(content);
            string? Value(string name) =>
                root.Elements().FirstOrDefault(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))
                    ?.Value.Trim() is { Length: > 0 and <= 200 } value ? value : null;
            return (Value("Name"), Value("Version"), Value("Author"));
        }
        catch (XmlException e)
        {
            Log.Write($"fomod/info.xml nicht lesbar: {e.Message}");
            return default;
        }
    }

    private static string FileName(string path) => path[(path.LastIndexOf('/') + 1)..];
}
