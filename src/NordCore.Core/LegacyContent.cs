using System.Buffers.Binary;

namespace NordCore.Core;

/// <summary>Was beim Import für die Special Edition umgewandelt wurde, und was sich nicht umwandeln ließ.</summary>
public sealed record LegacyReport(int Meshes, int Textures, List<string> Open)
{
    /// <summary>Für die Anzeige, etwa „33 Modelle“. Null, wenn nichts umzuwandeln war.</summary>
    public string? Summary => (Meshes, Textures) switch
    {
        (0, 0) => null,
        (_, 0) => Count(Meshes, "Modell", "Modelle"),
        (0, _) => Count(Textures, "Textur", "Texturen"),
        _ => $"{Count(Meshes, "Modell", "Modelle")} und {Count(Textures, "Textur", "Texturen")}",
    };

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
        var (failed, animations, archives) = (new List<string>(), 0, new List<string>());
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
                        Replace(file, LegacyMesh.Convert(ReadMesh(file)));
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
                // Havok nennt im Kopf, wie groß Zeiger sind: 4 Byte im alten Spiel, 8 im neuen.
                case ".hkx" when ReadStart(file) is { Length: > 16 } start && start[16] == 4:
                    Interlocked.Increment(ref animations);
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

        var open = new List<string>();
        if (failed.Count > 0)
        {
            const int Shown = 5;
            failed.Sort(StringComparer.OrdinalIgnoreCase);
            open.Add($"{(failed.Count == 1 ? "Ein Modell ist" : $"{failed.Count} Modelle sind")} für das alte Skyrim gemacht und ließ{(failed.Count == 1 ? "" : "en")} sich nicht umwandeln. "
                + $"Im Spiel können sie fehlen oder es abstürzen lassen. {string.Join(" ", failed.Take(Shown))}{(failed.Count > Shown ? " …" : "")}");
        }

        if (animations > 0)
        {
            open.Add($"{(animations == 1 ? "Eine Animation ist" : $"{animations} Animationen sind")} für das alte Skyrim gemacht. NordCore kann sie noch nicht umwandeln, im Spiel funktionieren sie nicht.");
        }

        if (archives.Count > 0)
        {
            open.Add($"{string.Join(", ", archives.Order(StringComparer.OrdinalIgnoreCase))}: Dieses Archiv ist für das alte Skyrim gemacht. NordCore kann es noch nicht umwandeln, sein Inhalt fehlt im Spiel.");
        }

        return meshes + textures + open.Count == 0 ? null : new LegacyReport(meshes, textures, open);
    }

    // Neu anlegen statt überschreiben: Die Datei kann mit dem entpackten Archiv verlinkt sein.
    private static void Replace(string file, byte[] content)
    {
        File.Delete(file);
        File.WriteAllBytes(file, content);
    }

    private static byte[] ReadMesh(string file) => new FileInfo(file).Length <= LargestFile
        ? File.ReadAllBytes(file)
        : throw new InvalidDataException("Es ist zu groß.");

    private static byte[] ReadStart(string file)
    {
        using var stream = File.OpenRead(file);
        var buffer = new byte[256];
        return buffer[..stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false)];
    }
}
