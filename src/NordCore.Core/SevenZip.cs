using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace NordCore.Core;

/// <summary>
/// Der mitgelieferte Kern von 7-Zip. Er entpackt 7z-Archive auf mehreren Kernen und ist dabei gut zehnmal so
/// schnell wie SharpCompress. Er schreibt keine Dateien, sondern gibt nur den Inhalt an NordCore weiter.
/// </summary>
internal sealed class SevenZip : IDisposable
{
    private readonly Process _process;
    private readonly string? _list;

    private SevenZip(Process process, string? list) => (_process, _list) = (process, list);

    internal static string Program { get; } = Path.Combine(AppContext.BaseDirectory, "tools", "7zip", "7za.exe");

    public static bool IsAvailable => File.Exists(Program);

    public Stream Stream => _process.StandardOutput.BaseStream;

    /// <summary>Gibt den Inhalt der Dateien hintereinander aus, in der Reihenfolge des Archivs.</summary>
    /// <param name="files">Nur diese Dateien, null für alle.</param>
    public static SevenZip Open(string archive, IReadOnlyCollection<string>? files, int threads)
    {
        string? list = null;
        var arguments = new List<string> { "x", "-so", "-bd", "-bse0", "-y", "-spd", $"-mmt={threads}" };
        if (files is not null)
        {
            list = Path.Combine(Path.GetTempPath(), $"NordCore-{Guid.NewGuid():N}.txt");
            File.WriteAllLines(list, files.Select(file => file.Replace('/', '\\')), new UTF8Encoding(false));
            arguments.AddRange(["-scsUTF-8", $"-i@{list}"]);
        }

        try
        {
            return new SevenZip(Start([.. arguments, "--", Path.GetFullPath(archive)]), list);
        }
        catch
        {
            Delete(list);
            throw;
        }
    }

    /// <summary>In welchem Block jede Datei liegt. Leere Dateien fehlen. Bei Problemen ist das Ergebnis leer oder lückenhaft.</summary>
    public static Dictionary<string, int> BlocksOf(string archive)
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        using var process = Start(["l", "-slt", "-ba", "-bse0", "-sccUTF-8", "--", Path.GetFullPath(archive)]);
        var path = "";
        while (process.StandardOutput.ReadLine() is { } line)
        {
            if (line.StartsWith("Path = ", StringComparison.Ordinal))
            {
                path = line["Path = ".Length..].Replace('\\', '/');
            }
            else if (line.StartsWith("Block = ", StringComparison.Ordinal) && int.TryParse(line["Block = ".Length..], out var block))
            {
                result[path] = block;
            }
        }

        process.WaitForExit();
        return result;
    }

    private static Process Start(IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(Program)
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            var process = Process.Start(start)!;
            process.StandardInput.Close();
            return process;
        }
        catch (Win32Exception e)
        {
            // Etwa weil ein Virenschutz es sperrt.
            throw new IOException($"7-Zip ließ sich nicht starten: {e.Message}", e);
        }
    }

    public void Stop()
    {
        try
        {
            _process.Kill();
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            // Schon beendet.
        }
    }

    public void Dispose()
    {
        Stop();
        // Danach ist das Archiv wieder frei.
        _process.WaitForExit(5000);
        _process.Dispose();
        Delete(_list);
    }

    private static void Delete(string? list)
    {
        if (list is not null)
        {
            File.Delete(list);
        }
    }
}
