using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace NordCore.Core;

/// <summary>
/// Ein Renderer aus einer .skmod. Skyrim zeichnet über d3d11.dll und dxgi.dll. Liegen gleichnamige Dateien neben SkyrimSE.exe, nimmt
/// Windows diese. So kann eine Mod das Zeichnen ganz übernehmen, etwa mit Vulkan, oder sich nur dazwischenschalten.
/// </summary>
internal static class Renderer
{
    public const string Folder = "renderer/";

    private static readonly string[] Entries = ["d3d11.dll", "dxgi.dll"];

    private static readonly HashSet<string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dll", ".ini", ".conf", ".json", ".toml", ".txt", ".hlsl", ".fx", ".fxh", ".cso", ".spv", ".dds", ".png",
    };

    // Diese Namen gehören Skyrim, SKSE oder ENB. Was sonst schon im Spielordner liegt, überschreibt NordCore ohnehin nie.
    private static readonly string[] Reserved = ["data", "creations", "mods", "skyrim", "enbseries", "skse64", "d3dcompiler_46e", "bink2w64", "steam_api64"];

    public static bool IsRenderer(IEnumerable<string> targets) =>
        targets.Any(target => Entries.Any(entry => target.Equals(Skse.GameFolderPrefix + entry, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Der Platz im Spielordner oder null, wenn die Datei dort nicht hindarf.</summary>
    /// <param name="path">Der Weg innerhalb von „renderer“.</param>
    public static string? TargetOf(string path) =>
        Types.Contains(Path.GetExtension(path)) && !Reserved.Any(name => path.StartsWith(name, StringComparison.OrdinalIgnoreCase)) ? Skse.GameFolderPrefix + path : null;

    /// <summary>Was an diesem Renderer nicht stimmt, sonst null.</summary>
    /// <param name="targets">Die Dateien im Spielordner und wie man ihren Inhalt liest.</param>
    public static string? ProblemOf(IReadOnlyList<(string Target, Func<byte[]> Read)> targets)
    {
        if (!IsRenderer(targets.Select(file => file.Target)))
        {
            return "Im Ordner „renderer“ fehlt eine d3d11.dll oder dxgi.dll. Über diese beiden zeichnet Skyrim, mindestens eine davon muss direkt darin liegen.";
        }

        return targets.Where(file => file.Target.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).FirstOrDefault(file => !Is64Bit(file.Read())).Target is { } wrong
            ? $"renderer/{wrong[Skse.GameFolderPrefix.Length..]} ist keine 64-Bit-DLL. Skyrim SE braucht die Ausgabe für 64 Bit, oft heißt ihr Ordner „x64“." : null;
    }

    private static bool Is64Bit(byte[] bytes)
    {
        try
        {
            using var pe = new PEReader(new MemoryStream(bytes));
            return pe.PEHeaders.CoffHeader.Machine == Machine.Amd64;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }
}
