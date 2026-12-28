using System.Security.Cryptography;

namespace NordCore.Core;

/// <summary>
/// Sorgt dafür, dass Skyrim die eigenen Bewegungen aller aktiven .skmod kennt. Dafür braucht es kein weiteres Programm und nur Sekundenbruchteile.
/// </summary>
/// <param name="data">Skyrims Data-Ordner.</param>
internal sealed class BehaviorBuilder(string root, string data)
{
    // Steigt, wenn dieselben Mods andere Dateien ergeben sollen.
    private const int Edition = 1;

    private readonly GeneratedFiles _store = new(root, "behaviors");

    /// <param name="files">Was im Spiel liegen soll, einschließlich dessen, was Pandora gebaut hat.</param>
    /// <param name="plugins">Die eingeschalteten Plugins. Nur zu ihnen lädt Skyrim auch die Archive.</param>
    /// <exception cref="InvalidDataException">Eine Datei passt nicht. Die Meldung nennt sie.</exception>
    public IReadOnlyList<DeployFile> Build(string profile, IReadOnlyDictionary<string, DeployFile> files, IEnumerable<string> plugins)
    {
        var lists = files.Values.Where(file => PackageOf(file.Target) is not null).OrderBy(file => file.Target, StringComparer.Ordinal).ToList();
        if (lists.Count == 0)
        {
            return [];
        }

        var archives = Archives(files, plugins);
        var loose = BehaviorPatch.Files.Select(files.GetValueOrDefault).OfType<DeployFile>();
        var fingerprint = GeneratedFiles.Fingerprint([
            $"{Edition}",
            .. lists.Select(file => $"{file.Target}|{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file.Source)))}"),
            .. loose.Select(file => $"{file.Target}|{file.ModId}"),
            .. archives.Select(archive => $"{archive}|{new FileInfo(archive).Length}|{File.GetLastWriteTimeUtc(archive).Ticks}"),
        ]);
        if (_store.Find(profile, fingerprint) is not { } known)
        {
            var clips = lists.SelectMany(file => CustomAnimations.ClipsOf(File.ReadAllBytes(file.Source), PackageOf(file.Target)!)).ToList();
            _store.Build(profile, fingerprint, (_, output) =>
            {
                // Sucht rückwärts, denn das zuletzt geladene Archiv gewinnt.
                var readers = archives.Reverse<string>().Select(archive => new GameArchives([archive])).ToList();
                foreach (var file in BehaviorPatch.Files)
                {
                    var content = files.TryGetValue(file, out var own) ? File.ReadAllBytes(own.Source) : readers.Select(reader => Read(reader, file)).FirstOrDefault(found => found is not null)
                        ?? throw new InvalidDataException($"In Skyrim fehlt {Path.GetFileName(file)}. Lass die Spieldateien von Steam überprüfen.");
                    var target = Path.Combine(output, file);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllBytes(target, BehaviorPatch.Apply(file, content, clips));
                }

                return [];
            });
            known = _store.Find(profile, fingerprint)!;
        }

        return known;
    }

    private static string? PackageOf(string target) =>
        target.Split('/') is [_, _, var package, _] && target.Equals(SkMod.AnimationsOf(package), StringComparison.OrdinalIgnoreCase) ? package : null;

    private static byte[]? Read(GameArchives archive, string file)
    {
        try
        {
            return archive.Read(file);
        }
        catch (InvalidDataException e)
        {
            Log.Write($"Archiv übergangen: {e.Message}");
            return null;
        }
    }

    // Erst Skyrim, dann je Plugin das Archiv mit demselben Namen.
    private List<string> Archives(IReadOnlyDictionary<string, DeployFile> files, IEnumerable<string> plugins) =>
    [
        Path.Combine(data, "Skyrim - Animations.bsa"),
        .. plugins.Select(plugin => Path.ChangeExtension(plugin, ".bsa")).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => files.TryGetValue(name, out var own) ? own.Source : Path.Combine(data, name)).Where(File.Exists),
    ];
}
