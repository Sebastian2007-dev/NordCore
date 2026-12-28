using System.Diagnostics;
using System.Globalization;
using NordCore.Core;

namespace NordCore.Core.Tests;

public sealed class ModArchiveTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("NordCore-").FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    // Eine große, viele kleine und leere Dateien, in mehreren Blöcken gepackt.
    private Dictionary<string, byte[]> Pack(string file, params string[] options)
    {
        var source = Directory.CreateDirectory(Path.Combine(_temp, "quelle")).FullName;
        var random = new Random(1);
        var files = new Dictionary<string, byte[]>();
        for (var index = 0; index < 120; index++)
        {
            var content = new byte[index switch { 0 or 50 => 24 << 20, _ when index % 10 == 0 => 0, _ => random.Next(1, 60_000) }];
            random.NextBytes(content.AsSpan(0, content.Length / 3));
            var name = $"textures/{index % 7}/Größe {index}.{(index % 2 == 0 ? "dds" : "wav")}";
            files[name] = content;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(source, name))!);
            File.WriteAllBytes(Path.Combine(source, name), content);
        }

        var start = new ProcessStartInfo(SevenZip.Program) { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = source };
        foreach (var argument in (string[])["a", "-bso0", "-mx1", .. options, file, "."])
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return files;
    }

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_temp, name)).FullName;

    [Theory]
    [InlineData("a.7z", "-ms=1m")]
    [InlineData("a.7z", "-ms=on")]
    [InlineData("a.7z", "-ms=off")]
    [InlineData("a.zip", "-tzip")]
    public void Alle_Dateien_kommen_unveraendert_an(string name, string option)
    {
        var file = Path.Combine(_temp, name);
        var files = Pack(file, option);
        using var archive = ModArchive.Open(file);
        var folder = Folder("ziel");
        archive.Extract(files.Keys.ToDictionary(path => path, path => "neu/" + path), folder);
        Assert.Equal(files.Count, Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Length);
        Assert.All(files, pair => Assert.Equal(pair.Value, File.ReadAllBytes(Path.Combine(folder, "neu", pair.Key))));
    }

    [Fact]
    public void Eine_Auswahl_entpackt_nur_diese_Dateien_und_meldet_den_Stand()
    {
        var file = Path.Combine(_temp, "a.7z");
        var files = Pack(file, "-ms=1m");
        var wanted = files.Where((_, index) => index > 40 && index % 5 == 0).ToDictionary();
        using var archive = ModArchive.Open(file);
        var watch = new ImportWatch();
        archive.Extract(wanted.Keys.ToDictionary(path => path), Folder("ziel"), watch);
        Assert.Equal(wanted.Count, Directory.GetFiles(Folder("ziel"), "*", SearchOption.AllDirectories).Length);
        Assert.All(wanted, pair => Assert.Equal(pair.Value, File.ReadAllBytes(Path.Combine(_temp, "ziel", pair.Key))));
        Assert.Equal(1, watch.Read(DateTime.UtcNow).Share);
    }

    [Fact]
    public void Ein_beschaedigtes_Archiv_wird_abgelehnt()
    {
        var file = Path.Combine(_temp, "a.7z");
        var files = Pack(file, "-mx0");
        var bytes = File.ReadAllBytes(file);
        bytes[bytes.Length / 2] ^= 1;
        File.WriteAllBytes(file, bytes);
        using var archive = ModArchive.Open(file);
        Assert.Throws<InvalidDataException>(() => archive.Extract(files.Keys.ToDictionary(path => path), Folder("ziel")));
    }

    [Fact]
    public void Abbrechen_beendet_das_Entpacken_und_gibt_alle_Dateien_frei()
    {
        var file = Path.Combine(_temp, "a.7z");
        var files = Pack(file);
        using var cancel = new CancellationTokenSource();
        using (var archive = ModArchive.Open(file))
        {
            Assert.ThrowsAny<OperationCanceledException>(() => archive.Extract(
                files.Keys.ToDictionary(path => path), Folder("ziel"), new Trigger(cancel.Cancel), cancel.Token));
        }

        Directory.Delete(Folder("ziel"), recursive: true);
        File.Delete(file);
    }

    private sealed class Trigger(Action action) : IProgress<ImportProgress>
    {
        public void Report(ImportProgress value) => action();
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    public void Der_Stand_nennt_Menge_Restzeit_und_Stillstand(string language)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
        var start = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        (int, int)? deployed = null;
        var watch = new ImportWatch(start, () => deployed);
        Assert.Null(watch.Read(start).Share);

        watch.Report(new ImportProgress(ImportStep.Extract, 8L << 30, 32L << 30, 5000, 20000, "textures/a.dds"));
        var status = watch.Read(start.AddSeconds(60));
        Assert.Equal("Wird entpackt: 25 %", status.Step);
        Assert.StartsWith("8,0 GB von 32,0 GB", status.Amount);
        Assert.Equal("Läuft seit 1:00  ·  noch etwa 3 Minuten", status.Time);
        Assert.Contains("sehr groß", status.Patience);

        // Ein verspäteter älterer Stand darf den Balken nicht zurückwerfen.
        watch.Report(new ImportProgress(ImportStep.Extract, 7L << 30, 32L << 30, 4000, 20000, "textures/b.dds"));
        Assert.Equal(0.25, watch.Read(start.AddSeconds(61)).Share);
        Assert.Contains("nichts Neues", watch.Read(start.AddSeconds(85)).Patience);

        watch.Report(new ImportProgress(ImportStep.Convert, 1, 20000, 1, 20000, "meshes/a.nif"));
        Assert.StartsWith("Wird geprüft", watch.Read(start.AddSeconds(90)).Step);

        // Beim Austauschen im Spiel gibt es kein Zurück mehr, aber weiter einen sichtbaren Stand.
        watch.Report(new ImportProgress(ImportStep.Finish, 1, 1, 20000, 20000, ""));
        Assert.False(watch.Read(start.AddSeconds(91)).CanCancel);
        deployed = (10000, 40000);
        status = watch.Read(start.AddSeconds(140));
        Assert.Equal("Dateien im Spiel werden ausgetauscht: 25 %", status.Step);
        Assert.Equal("10.000 von 40.000", status.Amount);
        Assert.DoesNotContain("abbrechen", status.Patience);
        watch.Report(new ImportProgress(ImportStep.Clean, 1, 1, 20000, 20000, ""));
        Assert.StartsWith("Alte Fassung", watch.Read(start.AddSeconds(141)).Step);
    }
}
