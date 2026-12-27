using System.Globalization;
using System.Text;

namespace NordCore.Core;

public readonly record struct IniKey(string Section, string Key);

/// <summary>INI-Datei, die beim Ändern alle übrigen Zeilen unverändert lässt.</summary>
public sealed class IniFile
{
    private readonly List<string> _lines;

    private IniFile(IEnumerable<string> lines) => _lines = lines.ToList();

    public static IniFile Parse(string text) => new(text.ReplaceLineEndings("\n").Split('\n'));

    // Latin1 bildet jedes Byte eindeutig ab, dadurch bleiben auch fremde Zeichen erhalten.
    public static IniFile Load(string file) => Parse(File.ReadAllText(file, Encoding.Latin1));

    public void Save(string file)
    {
        var temp = file + ".tmp";
        File.WriteAllText(temp, ToString(), Encoding.Latin1);
        File.Move(temp, file, overwrite: true);
    }

    public override string ToString() => string.Join("\r\n", _lines);

    public string? Get(IniKey key) => Find(key, out _) is var index and >= 0
        ? _lines[index][(_lines[index].IndexOf('=') + 1)..].Trim()
        : null;

    public void Set(IniKey key, string value)
    {
        var index = Find(key, out var sectionEnd);
        if (index >= 0)
        {
            if (!SameValue(Get(key), value))
            {
                _lines[index] = $"{_lines[index][.._lines[index].IndexOf('=')]}={value}";
            }
        }
        else if (sectionEnd >= 0)
        {
            _lines.Insert(sectionEnd, $"{key.Key}={value}");
        }
        else
        {
            var end = _lines.Count > 0 && _lines[^1].Length == 0 ? _lines.Count - 1 : _lines.Count;
            _lines.InsertRange(end, [$"[{key.Section}]", $"{key.Key}={value}"]);
        }
    }

    public IEnumerable<KeyValuePair<IniKey, string>> Entries()
    {
        var section = "";
        foreach (var line in _lines)
        {
            if (SectionName(line) is { } name)
            {
                section = name;
            }
            else if (KeyName(line) is { } key)
            {
                yield return new(new IniKey(section, key), line[(line.IndexOf('=') + 1)..].Trim());
            }
        }
    }

    /// <summary>Vergleicht Werte so, wie das Spiel sie liest: 3000 und 3000.0000 sind gleich.</summary>
    public static bool SameValue(string? a, string? b) =>
        decimal.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
        && decimal.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            ? x == y
            : string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // sectionEnd: Zeile, vor der ein neuer Eintrag eingefügt wird; -1, wenn der Abschnitt fehlt.
    private int Find(IniKey key, out int sectionEnd)
    {
        sectionEnd = -1;
        var inside = false;
        for (var i = 0; i < _lines.Count; i++)
        {
            if (SectionName(_lines[i]) is { } name)
            {
                inside = name.Equals(key.Section, StringComparison.OrdinalIgnoreCase);
            }
            else if (inside && key.Key.Equals(KeyName(_lines[i]), StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }

            if (inside && _lines[i].Trim().Length > 0)
            {
                sectionEnd = i + 1;
            }
        }

        return -1;
    }

    private static string? SectionName(string line)
    {
        line = line.Trim();
        return line.StartsWith('[') && line.EndsWith(']') ? line[1..^1] : null;
    }

    private static string? KeyName(string line)
    {
        var equals = line.IndexOf('=');
        return equals > 0 && !line.TrimStart().StartsWith(';') ? line[..equals].Trim() : null;
    }
}
