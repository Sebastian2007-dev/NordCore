using System.Buffers.Binary;

namespace NordCore.Core;

/// <summary>Was beim Import für die Special Edition umgewandelt wurde, und was sich nicht umwandeln ließ.</summary>
public sealed record LegacyReport(int Meshes, int Textures, List<string> Open, int Animations = 0)
{
    /// <summary>Für die Anzeige, etwa „33 Modelle“. Null, wenn nichts umzuwandeln war.</summary>
    public string? Summary
    {
        get
        {
            var parts = new[] { (Meshes, "Modell", "Modelle"), (Textures, "Textur", "Texturen"), (Animations, "Animation", "Animationen") }
                .Where(part => part.Item1 > 0).Select(part => Count(part.Item1, part.Item2, part.Item3)).ToList();
            return parts.Count == 0 ? null : parts.Count == 1 ? parts[0] : $"{string.Join(", ", parts.SkipLast(1))} und {parts[^1]}";
        }
    }

    private static string Count(int number, string one, string many) => $"{number} {(number == 1 ? one : many)}";
}

/// <summary>Findet in einer entpackten Mod Dateien für das Skyrim von 2011 (LE) und wandelt sie um.</summary>
internal static class LegacyContent
{
    private const uint LastLegacyArchive = 104;

    // Es gibt Mods mit kaputten Modellen von mehreren GB, die in keinen Speicher passen.
    private const long LargestFile = 1L << 30;

    /// <summary>Ändert nur die Kopie in NordCores Ablage. Was sich nicht umwandeln lässt, bleibt, wie es ist.</summary>
    /// <returns>Null, wenn nichts davon für LE gemacht ist.</returns>
    public static LegacyReport? Convert(
        string folder, IReadOnlyCollection<string> files, IProgress<ImportProgress>? progress = null, CancellationToken cancel = default)
    {
        var (meshes, textures) = (0, 0);
        var (failed, animations, failedAnimations, archives) = (new List<string>(), 0, new List<string>(), new List<string>());
        var guard = new Lock();
        var done = 0;
        // Große Texturen brauchen viel Speicher, deshalb nur wenige gleichzeitig.
        Workers.Run(files, Math.Min(4, Workers.Count), cancel, name =>
        {
            var file = Path.Combine(folder, name);
            switch (Path.GetExtension(name).ToLowerInvariant())
            {
                case ".nif" when LegacyMesh.IsLegacy(ReadStart(file)):
                    try
                    {
                        Replace(file, LegacyMesh.Convert(ReadWhole(file)));
                        Interlocked.Increment(ref meshes);
                    }
                    catch (InvalidDataException e)
                    {
                        Log.Write($"Modell nicht umgewandelt: {name}: {e.Message}");
                        lock (guard)
                        {
                            failed.Add($"{Path.GetFileName(name)}: {e.Message}");
                        }
                    }

                    break;
                case ".dds" when new FileInfo(file).Length <= LargestFile && LegacyTexture.IsLegacy(ReadStart(file)):
                    Replace(file, LegacyTexture.Convert(File.ReadAllBytes(file)));
                    Interlocked.Increment(ref textures);
                    break;
                case ".hkx" when LegacyAnimation.IsLegacy(ReadStart(file)):
                    try
                    {
                        Replace(file, LegacyAnimation.Convert(ReadWhole(file)));
                        Interlocked.Increment(ref animations);
                    }
                    catch (InvalidDataException e)
                    {
                        Log.Write($"Animation nicht umgewandelt: {name}: {e.Message}");
                        lock (guard)
                        {
                            failedAnimations.Add(Path.GetFileName(name));
                        }
                    }

                    break;
                case ".bsa" when ReadStart(file) is { Length: > 8 } start && start.AsSpan().StartsWith("BSA\0"u8)
                    && BinaryPrimitives.ReadUInt32LittleEndian(start.AsSpan(4)) <= LastLegacyArchive:
                    lock (guard)
                    {
                        archives.Add(name);
                    }

                    break;
            }

            var count = Interlocked.Increment(ref done);
            progress?.Report(new ImportProgress(ImportStep.Convert, count, files.Count, count, files.Count, name));
        });

        const int Shown = 5;
        var open = new List<string>();
        if (failed.Count > 0)
        {
            failed.Sort(StringComparer.OrdinalIgnoreCase);
            open.Add($"{(failed.Count == 1 ? "Ein Modell ist" : $"{failed.Count} Modelle sind")} für das alte Skyrim gemacht und ließ{(failed.Count == 1 ? "" : "en")} sich nicht umwandeln. "
                + $"Im Spiel können sie fehlen oder es abstürzen lassen. {string.Join(" ", failed.Take(Shown))}{(failed.Count > Shown ? " …" : "")}");
        }

        if (failedAnimations.Count > 0)
        {
            failedAnimations.Sort(StringComparer.OrdinalIgnoreCase);
            open.Add($"{(failedAnimations.Count == 1 ? "Eine Bewegungsdatei ist" : $"{failedAnimations.Count} Bewegungsdateien sind")} für das alte Skyrim gemacht und ließ{(failedAnimations.Count == 1 ? "" : "en")} sich nicht umwandeln. "
                + $"Bewegungen daraus können im Spiel fehlen: {string.Join(", ", failedAnimations.Take(Shown))}{(failedAnimations.Count > Shown ? " …" : "")}");
        }

        if (archives.Count > 0)
        {
            open.Add($"{string.Join(", ", archives.Order(StringComparer.OrdinalIgnoreCase))}: Dieses Archiv ist für das alte Skyrim gemacht. NordCore kann es noch nicht umwandeln, sein Inhalt fehlt im Spiel.");
        }

        return meshes + textures + animations + open.Count == 0 ? null : new LegacyReport(meshes, textures, open, animations);
    }

    // Neu anlegen statt überschreiben: Die Datei kann mit dem entpackten Archiv verlinkt sein.
    private static void Replace(string file, byte[] content)
    {
        File.Delete(file);
        File.WriteAllBytes(file, content);
    }

    private static byte[] ReadWhole(string file) => new FileInfo(file).Length <= LargestFile
        ? File.ReadAllBytes(file)
        : throw new InvalidDataException("Es ist zu groß.");

    private static byte[] ReadStart(string file)
    {
        using var stream = File.OpenRead(file);
        var buffer = new byte[256];
        return buffer[..stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false)];
    }
}
