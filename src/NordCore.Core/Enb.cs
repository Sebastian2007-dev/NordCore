using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>
/// ENB verändert Licht und Farben. Die Lizenz verbietet die Verbreitung über Download-Programme, deshalb
/// lädt der Nutzer es selbst im Browser. NordCore setzt es nur unverändert neben SkyrimSE.exe ein.
/// </summary>
public static class Enb
{
    /// <summary>Die Übersicht, damit immer die neueste Version zu sehen ist.</summary>
    public const string DownloadPage = "http://enbdev.com/download_mod_tesskyrimse.html";

    private const string Library = "d3d11.dll";
    private const string Compiler = "d3dcompiler_46e.dll";
    private const string Settings = "enbseries.ini";

    // Neben SkyrimSE.exe darf nur landen, was sicher zu ENB gehört.
    private static readonly HashSet<string> EffectTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ini", ".fx", ".fxh", ".h", ".txt", ".bmp", ".png", ".dds", ".tga", ".jpg",
    };

    public static bool IsEnb(IEnumerable<string> targets) =>
        targets.Contains(Skse.GameFolderPrefix + Library, StringComparer.OrdinalIgnoreCase);

    /// <summary>Ein Preset gibt ENB erst seinen Look und läuft nicht ohne ENB.</summary>
    public static bool IsPreset(IReadOnlyCollection<string> targets) =>
        !IsEnb(targets) && targets.Contains(Skse.GameFolderPrefix + Settings, StringComparer.OrdinalIgnoreCase);

    public static DownloadWatcher Downloads(string folder) => new(
        folder,
        name => name.Contains("enbseries", StringComparison.OrdinalIgnoreCase),
        archive => IsEnb(ModAnalysis.Of(archive).Files.Select(file => file.Target)));

    /// <summary>Liefert null, wenn das Archiv kein ENB enthält.</summary>
    internal static ModAnalysis? ReadProgram(ModArchive archive)
    {
        var paths = archive.Files.Select(file => file.Path).ToList();
        if (!paths.Any(path => IsNamed(path, Compiler)))
        {
            return null;
        }

        // ENB gibt es für viele Spiele, der Aufbau ist oft derselbe.
        var file = Regex.Match(Path.GetFileName(archive.FullPath), @"enbseries_(?<game>[a-z0-9]+)_v(?<major>\d)(?<minor>\d+)", RegexOptions.IgnoreCase);
        var roots = RootsOf(paths, Library).Intersect(RootsOf(paths, Compiler), StringComparer.OrdinalIgnoreCase).ToList();
        if (roots.Count != 1 || (file.Success && !file.Groups["game"].Value.Equals("skyrimse", StringComparison.OrdinalIgnoreCase)))
        {
            return new ModAnalysis("ENBSeries", null, null, "Das ist ENB, aber nicht die Ausgabe für Skyrim SE und AE.", [], [], []);
        }

        var (files, skipped) = Pick(archive, roots[0], withProgram: true);
        return new ModAnalysis(
            "ENBSeries", file.Success ? $"{file.Groups["major"].Value}.{file.Groups["minor"].Value}" : null, "Boris Vorontsov", null, files, skipped,
            ["ENB enthält Programmcode, den Skyrim beim Start lädt. Importiere es nur, wenn es von enbdev.com stammt."]);
    }

    /// <summary>Liefert null, wenn das Archiv kein Preset ist.</summary>
    internal static ModAnalysis? ReadPreset(ModArchive archive, string name, string? version, string? author)
    {
        var paths = archive.Files.Select(file => file.Path).ToList();
        var roots = RootsOf(paths, Settings);
        // Eine gewöhnliche Mod, der nur nebenbei ein Preset beiliegt.
        if (roots.Count == 0 || ModAnalysis.FindRoots(paths.Where(path => !roots.Any(root => path.StartsWith(root, StringComparison.OrdinalIgnoreCase)))).Count > 0)
        {
            return null;
        }

        if (roots.Count > 1)
        {
            return new ModAnalysis(name, version, author,
                $"Das Archiv enthält mehrere Varianten, zwischen denen NordCore nicht raten will: {string.Join(", ", roots)}", [], [], []);
        }

        var (files, skipped) = Pick(archive, roots[0], withProgram: false);
        return new ModAnalysis(name, version, author, null, files, skipped, []);
    }

    /// <summary>
    /// Auswahl-Installer kennen nur den Data-Ordner und legen ein Preset deshalb dort oder in einem Unterordner wie
    /// "Root" ab. Liefert für diese Dateien den richtigen Platz, "" für unnötige und null für alle anderen.
    /// </summary>
    internal static Func<string, string?> RelocatePreset(IEnumerable<string> targets)
    {
        if (RootsOf(targets, Settings) is not [var root])
        {
            return _ => null;
        }

        // Direkt in Data liegen neben dem Preset auch gewöhnliche Dateien, die dort bleiben.
        return path => !path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? null
            : TargetOf(path[root.Length..], withProgram: false) ?? (root.Length > 0 ? "" : null);
    }

    private static (List<ModFile> Files, List<string> Skipped) Pick(ModArchive archive, string root, bool withProgram)
    {
        var files = new List<ModFile>();
        var skipped = new List<string>();
        foreach (var file in archive.Files)
        {
            if (file.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && TargetOf(file.Path[root.Length..], withProgram) is { } target)
            {
                files.Add(new ModFile(file.Path, target, file.Size));
            }
            else
            {
                skipped.Add(file.Path);
            }
        }

        return (files, skipped);
    }

    private static string? TargetOf(string path, bool withProgram)
    {
        if (path.StartsWith("data/", StringComparison.OrdinalIgnoreCase))
        {
            return path["data/".Length..] is var target && ModAnalysis.IsAllowed(target) ? target : null;
        }

        var type = Path.GetExtension(path);
        var belongs = path.Contains('/')
            ? path.StartsWith("enbseries/", StringComparison.OrdinalIgnoreCase) && EffectTypes.Contains(type)
            : (withProgram && (IsNamed(path, Library) || IsNamed(path, Compiler)))
                || type.Equals(".fx", StringComparison.OrdinalIgnoreCase)
                || (path.StartsWith("enb", StringComparison.OrdinalIgnoreCase) && EffectTypes.Contains(type));
        return belongs ? Skse.GameFolderPrefix + path : null;
    }

    // Die flachsten Ordner mit dieser Datei.
    private static List<string> RootsOf(IEnumerable<string> paths, string file) => paths
        .Where(path => IsNamed(path, file)).Select(path => path[..^file.Length]).Distinct(StringComparer.OrdinalIgnoreCase)
        .GroupBy(root => root.Count(c => c == '/')).MinBy(group => group.Key)?.ToList() ?? [];

    private static bool IsNamed(string path, string file) => $"/{path}".EndsWith("/" + file, StringComparison.OrdinalIgnoreCase);
}
