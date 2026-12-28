using System.Diagnostics;
using System.Globalization;
using System.IO.Hashing;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>Der Stand des Spiels, gegen den Bedingungen geprüft werden. Pfade gelten ab Data, "../" ist der Spielordner.</summary>
internal sealed class RuleContext(string data, IEnumerable<string> active)
{
    private readonly HashSet<string> _active = active.ToHashSet(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _results = new(StringComparer.Ordinal);

    public IReadOnlySet<string> Active => _active;

    public string Data { get; } = Path.GetFullPath(data);

    /// <summary>Eine unverständliche Bedingung gilt als nicht erfüllt, damit neue Regeln nie den Start verhindern.</summary>
    public bool IsTrue(string? condition)
    {
        if (condition is null)
        {
            return true;
        }

        if (!_results.TryGetValue(condition, out var result))
        {
            try
            {
                result = new RuleCondition(condition, this).Evaluate();
            }
            catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException or InvalidDataException or RegexMatchTimeoutException)
            {
                Log.Write($"Bedingung nicht auswertbar: {condition}: {e.Message}");
            }

            _results[condition] = result;
        }

        return result;
    }

    /// <summary>Liefert null für Pfade außerhalb des Spielordners.</summary>
    public string? PathOf(string path)
    {
        try
        {
            var full = Path.GetFullPath(Path.Combine(Data, path));
            return full.StartsWith(Path.GetDirectoryName(Data)!.TrimEnd('\\') + '\\', StringComparison.OrdinalIgnoreCase) ? full : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public bool Exists(string path) => PathOf(path) is { } full && Path.Exists(full);
}

/// <summary>Wertet eine Bedingung der Regelliste aus, etwa: active("A.esp") and not file("B.esp").</summary>
internal sealed class RuleCondition(string text, RuleContext context)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);
    private static readonly Dictionary<string, (long Size, DateTime Modified, uint Checksum)> Checksums = new(StringComparer.OrdinalIgnoreCase);

    private int _position;

    public static bool IsPattern(string name) => name.IndexOfAny([':', '\\', '*', '?', '|']) >= 0;

    public static Regex? CreatePattern(string pattern)
    {
        try
        {
            return new Regex($"^(?:{pattern})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout);
        }
        catch (ArgumentException e)
        {
            Log.Write($"Muster nicht lesbar: {pattern}: {e.Message}");
            return null;
        }
    }

    public bool Evaluate()
    {
        var result = Or(true);
        return Peek() == '\0' ? result : throw Unexpected();
    }

    // run: Steht das Ergebnis schon fest, wird nur noch die Schreibweise gelesen.
    private bool Or(bool run)
    {
        var result = And(run);
        while (TakeWord("or"))
        {
            result |= And(run && !result);
        }

        return result;
    }

    private bool And(bool run)
    {
        var result = Single(run);
        while (TakeWord("and"))
        {
            result &= Single(run && result);
        }

        return result;
    }

    private bool Single(bool run)
    {
        if (TakeWord("not"))
        {
            return !Single(run);
        }

        if (Take('('))
        {
            var result = Or(run);
            Require(')');
            return result;
        }

        var name = ReadWhile(c => char.IsAsciiLetterLower(c) || c == '_');
        Require('(');
        var arguments = new List<string>();
        do
        {
            arguments.Add(ReadArgument());
        }
        while (Take(','));

        Require(')');
        return run && Call(name, arguments);
    }

    private bool Call(string name, List<string> arguments) => (name, arguments.Count) switch
    {
        ("file", 1) => IsPattern(arguments[0]) ? Matches(arguments[0]).Any() : context.Exists(arguments[0]),
        ("many", 1) => Matches(arguments[0]).Skip(1).Any(),
        ("active", 1) => IsPattern(arguments[0]) ? ActiveMatches(arguments[0]).Any() : context.Active.Contains(arguments[0]),
        ("many_active", 1) => ActiveMatches(arguments[0]).Skip(1).Any(),
        ("readable", 1) => context.PathOf(arguments[0]) is { } path && IsReadable(path),
        ("file_size", 2) => FileOf(arguments[0]) is { } path && new FileInfo(path).Length.ToString(CultureInfo.InvariantCulture) == arguments[1],
        ("is_master", 1) => FileOf(arguments[0]) is { } path && ModAnalysis.IsPlugin(Path.GetFileName(path)) && ModPlugin.Read(path).IsMaster,
        ("is_executable", 1) => FileOf(arguments[0]) is { } path && IsExecutable(path),
        ("checksum", 2) => FileOf(arguments[0]) is { } path
            && uint.TryParse(arguments[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var checksum) && ChecksumOf(path) == checksum,
        ("version", 3) => FileOf(arguments[0]) is { } path && Compare(VersionOf(path), arguments),
        ("product_version", 3) => FileOf(arguments[0]) is { } path && Compare(FileVersionInfo.GetVersionInfo(path).ProductVersion, arguments),
        ("filename_version", 3) => Matches(arguments[0]).Any(match => match.Groups.Count > 1 && Compare(match.Groups[1].Value, arguments)),
        ("description_contains", 2) => FileOf(arguments[0]) is { } path && ModAnalysis.IsPlugin(Path.GetFileName(path))
            && ModPlugin.ReadDescription(path) is { } description && Contains(description, arguments[1]),
        _ => throw new FormatException($"unbekannte Funktion {name}"),
    };

    private static bool Contains(string text, string pattern)
    {
        try
        {
            return Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase, Timeout);
        }
        catch (ArgumentException e)
        {
            throw new FormatException(e.Message, e);
        }
    }

    private string? FileOf(string path) => context.PathOf(path) is { } full && File.Exists(full) ? full : null;

    private IEnumerable<string> ActiveMatches(string pattern) => CreatePattern(pattern) is { } regex ? context.Active.Where(name => regex.IsMatch(name)) : [];

    // Nur der Dateiname ist ein Muster, der Ordner davor steht fest.
    private IEnumerable<Match> Matches(string pattern)
    {
        var slash = pattern.LastIndexOf('/');
        return context.PathOf(slash < 0 ? "." : pattern[..slash] + "/.") is { } folder && Directory.Exists(folder)
            && CreatePattern(pattern[(slash + 1)..]) is { } regex
            ? Directory.EnumerateFileSystemEntries(folder).Select(path => regex.Match(Path.GetFileName(path))).Where(match => match.Success)
            : [];
    }

    private static bool IsReadable(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                return true;
            }

            using var stream = File.OpenRead(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsExecutable(string path)
    {
        using var stream = File.OpenRead(path);
        return stream.ReadByte() == 'M' && stream.ReadByte() == 'Z';
    }

    internal static uint ChecksumOf(string path)
    {
        var info = new FileInfo(path);
        lock (Checksums)
        {
            if (Checksums.TryGetValue(path, out var known) && known.Size == info.Length && known.Modified == info.LastWriteTimeUtc)
            {
                return known.Checksum;
            }
        }

        var crc = new Crc32();
        using (var stream = File.OpenRead(path))
        {
            var buffer = new byte[256 * 1024];
            for (int read; (read = stream.Read(buffer)) > 0;)
            {
                crc.Append(buffer.AsSpan(0, read));
            }
        }

        lock (Checksums)
        {
            Checksums[path] = (info.Length, info.LastWriteTimeUtc, crc.GetCurrentHashAsUInt32());
        }

        return crc.GetCurrentHashAsUInt32();
    }

    // Plugins haben kein Versionsfeld, viele nennen sie in der Beschreibung.
    private static string? VersionOf(string path)
    {
        if (!ModAnalysis.IsPlugin(Path.GetFileName(path)))
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return info.FileVersion is null ? null : $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}";
        }

        var description = ModPlugin.ReadDescription(path) ?? "";
        var match = Regex.Match(description, @"\b(?:version|ver|v|rev|r)[:.\s]*(\d[\w.,]*(?:-[\w.]+)?)", RegexOptions.IgnoreCase);
        match = match.Success ? match : Regex.Match(description, @"(\d+(?:\.\d+)+[a-z]?)", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value.TrimEnd('.', ',') : null;
    }

    // Die Liste kennt zwei Schreibweisen, der Vergleich steht vor oder nach der Version.
    private static bool Compare(string? actual, List<string> arguments)
    {
        if (string.IsNullOrWhiteSpace(actual))
        {
            return false;
        }

        var (sign, wanted) = arguments[1].Trim('=', '<', '>', '!').Length == 0 ? (arguments[1], arguments[2]) : (arguments[2], arguments[1]);
        var order = CompareVersions(actual, wanted);
        return sign switch
        {
            "==" => order == 0,
            "!=" => order != 0,
            "<" => order < 0,
            ">" => order > 0,
            "<=" => order <= 0,
            ">=" => order >= 0,
            _ => throw new FormatException($"unbekannter Vergleich {sign}"),
        };
    }

    internal static int CompareVersions(string a, string b)
    {
        var (first, second) = (Split(a), Split(b));
        for (var i = 0; i < Math.Max(first.Release.Length, second.Release.Length); i++)
        {
            if (CompareParts(first.Release.ElementAtOrDefault(i) ?? "0", second.Release.ElementAtOrDefault(i) ?? "0") is not 0 and var order)
            {
                return order;
            }
        }

        // Eine Vorabversion liegt vor der fertigen.
        if (first.Early.Length == 0 || second.Early.Length == 0)
        {
            return second.Early.Length.CompareTo(first.Early.Length);
        }

        for (var i = 0; i < Math.Min(first.Early.Length, second.Early.Length); i++)
        {
            if (CompareParts(first.Early[i], second.Early[i]) is not 0 and var order)
            {
                return order;
            }
        }

        return first.Early.Length.CompareTo(second.Early.Length);
    }

    private static (string[] Release, string[] Early) Split(string version)
    {
        version = Regex.Replace(version.Trim(), @"^(\d+), (\d+), (\d+), (\d+)$", "$1.$2.$3.$4").Split('+')[0];
        var cut = version.IndexOfAny(['-', ' ', ':', '_']);
        return (
            (cut < 0 ? version : version[..cut]).Split('.', ','),
            cut < 0 ? [] : version[(cut + 1)..].Split('.', '-', ' ', ':', '_'));
    }

    private static int CompareParts(string a, string b)
    {
        static (decimal? Number, string Tail) Read(string part)
        {
            var digits = part.TakeWhile(char.IsAsciiDigit).Take(28).Count();
            return (digits == 0 ? null : decimal.Parse(part.AsSpan(0, digits), CultureInfo.InvariantCulture), part[digits..].ToLowerInvariant());
        }

        var (first, second) = (Read(a), Read(b));
        // Text ohne Zahl davor gilt als größer.
        var order = (first.Number, second.Number) switch
        {
            (null, null) => 0,
            (null, _) => 1,
            (_, null) => -1,
            var (x, y) => decimal.Compare(x.Value, y.Value),
        };
        return order != 0 ? order : string.CompareOrdinal(first.Tail, second.Tail);
    }

    private string ReadArgument()
    {
        if (!Take('"'))
        {
            return ReadWhile(c => c is not (',' or ')') && !char.IsWhiteSpace(c));
        }

        var end = text.IndexOf('"', _position);
        if (end < 0)
        {
            throw Unexpected();
        }

        var value = text[_position..end];
        _position = end + 1;
        return value;
    }

    private string ReadWhile(Func<char, bool> fits)
    {
        Peek();
        var start = _position;
        while (_position < text.Length && fits(text[_position]))
        {
            _position++;
        }

        return _position > start ? text[start.._position] : throw Unexpected();
    }

    private char Peek()
    {
        while (_position < text.Length && char.IsWhiteSpace(text[_position]))
        {
            _position++;
        }

        return _position < text.Length ? text[_position] : '\0';
    }

    private bool Take(char wanted)
    {
        if (Peek() != wanted)
        {
            return false;
        }

        _position++;
        return true;
    }

    private bool TakeWord(string word)
    {
        Peek();
        var end = _position + word.Length;
        if (string.CompareOrdinal(text, _position, word, 0, word.Length) != 0 || (end < text.Length && (char.IsLetter(text[end]) || text[end] == '_')))
        {
            return false;
        }

        _position = end;
        return true;
    }

    private void Require(char wanted)
    {
        if (!Take(wanted))
        {
            throw Unexpected();
        }
    }

    private FormatException Unexpected() => new($"unerwartet an Stelle {_position}");
}
