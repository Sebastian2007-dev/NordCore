using System.Diagnostics.Eventing.Reader;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NordCore.Core;

/// <summary>Ein Absturz von Skyrim.</summary>
/// <param name="Module">Die Datei, in der er geschah, etwa SkyrimSE.exe oder die DLL einer Mod.</param>
/// <param name="Files">Dateien, die der Absturzbericht nennt, häufig genannte zuerst.</param>
/// <param name="HasReport">Es gibt einen ausführlichen Bericht einer Mod wie Crash Logger.</param>
public sealed record CrashInfo(string? Module, IReadOnlyList<string> Files, bool HasReport)
{
    private const int MaxSize = 20 * 1024 * 1024;

    // Berichte entstehen manchmal erst kurz nach dem Ende.
    private static readonly TimeSpan Delay = TimeSpan.FromMinutes(1);

    /// <summary>Sucht nach einem Absturz in dieser Spielzeit, erst im Bericht einer Mod, dann bei Windows.</summary>
    /// <param name="skseFolder">Dort legen Mods wie Crash Logger ihre Berichte ab.</param>
    public static CrashInfo? Find(string skseFolder, DateTime startedUtc, DateTime endedUtc) =>
        FromReports(skseFolder, startedUtc, endedUtc + Delay) ?? FromWindows(startedUtc, endedUtc + Delay);

    internal static CrashInfo? FromReports(string folder, DateTime fromUtc, DateTime untilUtc)
    {
        try
        {
            var report = new[] { folder, Path.Combine(folder, "Crashlogs") }.Where(Directory.Exists)
                .SelectMany(path => new DirectoryInfo(path).EnumerateFiles("crash*.log"))
                .Where(file => Regex.IsMatch(file.Name, @"^crash[-_]?\d", RegexOptions.IgnoreCase) && file.LastWriteTimeUtc >= fromUtc && file.LastWriteTimeUtc <= untilUtc && file.Length < MaxSize)
                .MaxBy(file => file.LastWriteTimeUtc);
            return report is null ? null : ParseReport(File.ReadLines(report.FullName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Absturzbericht nicht lesbar: {e.Message}");
            return null;
        }
    }

    internal static CrashInfo ParseReport(IEnumerable<string> lines)
    {
        string? module = null;
        var files = new List<string>();
        var relevant = false;
        foreach (var line in lines)
        {
            if (line.Length > 0 && !char.IsWhiteSpace(line[0]))
            {
                relevant = line.Contains("CALL STACK") || line.StartsWith("REGISTERS") || line.Contains("RELEVANT OBJECTS");
                module ??= Regex.Match(line, @"^Unhandled .*? at 0x[0-9A-F]+ (?<module>[^+]+)\+[0-9A-F]+", RegexOptions.IgnoreCase) is { Success: true } match
                    ? match.Groups["module"].Value.Trim() : null;
            }
            else if (relevant && !line.Contains("][S]"))
            {
                // "[S]" sind nur Reste im Speicher, keine echten Aufrufe.
                files.AddRange(Regex.Matches(line, @"(?<file>[^\s""()]+\.dll)\+|""(?<file>[^""]+\.es[pml])""", RegexOptions.IgnoreCase)
                    .Select(match => match.Groups["file"].Value).Distinct(StringComparer.OrdinalIgnoreCase));
            }
        }

        return new CrashInfo(module, files.GroupBy(file => file, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count()).Select(group => group.Key).ToList(), true);
    }

    // Windows vermerkt jeden Absturz im Ereignisprotokoll, das jeder lesen darf.
    private static CrashInfo? FromWindows(DateTime fromUtc, DateTime untilUtc)
    {
        try
        {
            var query = new EventLogQuery("Application", PathType.LogName,
                $"*[System[Provider[@Name='Application Error'] and EventID=1000 and TimeCreated[@SystemTime>='{fromUtc:yyyy-MM-ddTHH:mm:ss.fffZ}' and @SystemTime<='{untilUtc:yyyy-MM-ddTHH:mm:ss.fffZ}']]]") { ReverseDirection = true };
            using var reader = new EventLogReader(query);
            while (reader.ReadEvent() is { } entry)
            {
                using (entry)
                {
                    if (ParseEvent(entry.ToXml()) is { } crash)
                    {
                        return crash;
                    }
                }
            }
        }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            Log.Write($"Ereignisprotokoll nicht lesbar: {e.Message}");
        }

        return null;
    }

    /// <summary>Die Angaben stehen immer in derselben Reihenfolge, Namen haben sie nur in neueren Windows-Versionen.</summary>
    internal static CrashInfo? ParseEvent(string xml)
    {
        var data = XDocument.Parse(xml).Descendants().Where(element => element.Name.LocalName == "Data").Select(element => element.Value).ToList();
        return data.Count > 3 && data[0].Equals("SkyrimSE.exe", StringComparison.OrdinalIgnoreCase) ? new CrashInfo(data[3], [], false) : null;
    }
}
