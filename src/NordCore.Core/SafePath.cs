using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>Prüft relative Pfade aus fremden Archiven, damit nichts außerhalb des Zielordners landet.</summary>
internal static class SafePath
{
    private static readonly char[] InvalidChars = Path.GetInvalidFileNameChars();

    /// <summary>Liefert den Pfad mit "/" als Trenner.</summary>
    /// <exception cref="InvalidDataException">Der Pfad ist unsicher oder unter Windows nicht möglich.</exception>
    public static string Normalize(string path)
    {
        var parts = path.Replace('\\', '/').Split('/').Where(part => part != ".").ToArray();
        if (parts.Length == 0 || parts.Any(IsUnsafe))
        {
            throw new InvalidDataException($"Unzulässiger Dateipfad: {path}");
        }

        return string.Join('/', parts);
    }

    private static bool IsUnsafe(string part) =>
        part.Length == 0
        || part.EndsWith('.')
        || part.EndsWith(' ')
        || part.IndexOfAny(InvalidChars) >= 0
        || Regex.IsMatch(part, @"^(con|prn|aux|nul|com\d|lpt\d)\s*(\.|$)", RegexOptions.IgnoreCase);
}
