using System.Text;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>Was SKSE über eine Erweiterung schreibt. Problem ist null, wenn sie geladen wurde.</summary>
public sealed record SkseLogEntry(string File, string? Problem, bool HasVersionData = true);

/// <summary>Das Protokoll, das SKSE bei jedem Spielstart neu schreibt.</summary>
/// <param name="Interrupted">Name der Erweiterung, bei der das Laden abbrach.</param>
public sealed record SkseLog(IReadOnlyList<SkseLogEntry> Plugins, string? Interrupted)
{
    private const string WrongGame = "Diese Ausgabe ist nicht für deine Skyrim-Version gemacht.";

    private static readonly Regex Result = new(@"^plugin (?<file>.+?\.dll) \([0-9A-F]{8} .* [0-9A-F]{8}\) (?<state>.+?)(?: (?<code>-?\d+))? \(handle \d+\)$", RegexOptions.IgnoreCase);
    private static readonly Regex Loading = new("^loading plugin \"(?<name>.*)\"$");

    /// <summary>Liefert null, wenn das Protokoll fehlt oder älter ist als dieser Spielstart.</summary>
    public static SkseLog? Read(string file, DateTime startedUtc)
    {
        try
        {
            // Die Uhr der Datei und die des Prozesses können leicht voneinander abweichen.
            if (!File.Exists(file) || File.GetLastWriteTimeUtc(file) < startedUtc.AddSeconds(-5))
            {
                return null;
            }

            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.Latin1);
            return Parse(reader);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"SKSE-Protokoll nicht lesbar: {e.Message}");
            return null;
        }
    }

    internal static SkseLog Parse(TextReader reader)
    {
        var plugins = new List<SkseLogEntry>();
        string? loading = null;
        var complete = false;
        while (!complete && reader.ReadLine() is { } line)
        {
            complete = line == "init complete";
            if (Loading.Match(line) is { Success: true } start)
            {
                loading = start.Groups["name"].Value;
            }
            else if (Result.Match(line) is { Success: true } result)
            {
                loading = null;
                var state = result.Groups["state"].Value;
                plugins.Add(new SkseLogEntry(result.Groups["file"].Value, ProblemOf(state, result.Groups["code"].Value), state != "no version data"));
            }
        }

        return new SkseLog(plugins, complete ? null : loading);
    }

    private static string? ProblemOf(string state, string code) => state switch
    {
        "loaded correctly" => null,
        "disabled, address library needs to be updated" => "Die Address Library fehlt oder kennt deine Skyrim-Version nicht.",
        "disabled, requires newer script extender" => "Sie braucht eine neuere Ausgabe von SKSE.",
        "reported as incompatible during load" => "Sie hat das Laden selbst abgelehnt, meist wegen der Skyrim-Version oder weil eine andere Mod fehlt.",
        "couldn't load plugin" when code == "126" => "Ihr fehlt eine andere Datei, oft eine weitere Mod oder die Visual-C++-Laufzeit von Microsoft.",
        "couldn't load plugin" => $"Windows konnte sie nicht laden (Fehler {code}).",
        "must be recompiled for new address library" or "no version data" or "LE plugin cannot be used with SE" => WrongGame,
        _ when state.Contains("fatal error") => "Sie ist beim Laden abgestürzt.",
        _ when state.StartsWith("disabled, incompatible") || state.StartsWith("disabled, only compatible")
            || state.StartsWith("disabled, unsupported") || state.StartsWith("disabled, bad version") => WrongGame,
        _ => $"SKSE meldet: {state}",
    };
}
