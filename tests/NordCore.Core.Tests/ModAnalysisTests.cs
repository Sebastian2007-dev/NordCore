using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class ModAnalysisTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private ModAnalysis Analyze(string name, params string[] paths)
    {
        using var archive = ModArchive.Open(Zip(_temp, name, paths.Select(path => (path, Text(path))).ToArray()));
        return ModAnalysis.Of(archive);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Data/")]
    [InlineData("Meine Mod 1.0/")]
    [InlineData("Meine Mod 1.0/data/")]
    public void Ordnervarianten_landen_richtig_in_Data(string prefix)
    {
        var result = Analyze("Mod.zip", $"{prefix}Mod.esp", $"{prefix}textures/a.dds", $"{prefix}eigenes/b.json", $"{prefix}readme.txt");
        Assert.Null(result.Problem);
        Assert.Equal(["Mod.esp", "textures/a.dds", "eigenes/b.json"], result.Files.Select(file => file.Target));
        Assert.Equal([$"{prefix}readme.txt"], result.Skipped);
        Assert.Equal(["Mod.esp"], result.Plugins);
    }

    [Fact]
    public void Programme_und_Zusatzvarianten_werden_ausgelassen()
    {
        var result = Analyze("Mod.zip", "meshes/a.nif", "meshes/setup.exe", "textures/x.dll", "SKSE/Plugins/x.dll", "Optional/textures/a.dds");
        Assert.Equal(["meshes/a.nif", "SKSE/Plugins/x.dll"], result.Files.Select(file => file.Target));
        Assert.Equal(3, result.Skipped.Count);
        Assert.True(result.NeedsSkse);
    }

    [Fact]
    public void Programme_einer_SKSE_Erweiterung_gehoeren_dazu()
    {
        var result = Analyze("Mod.zip", "SKSE/Plugins/x.dll", "SKSE/Plugins/x/Tools/Bauen.exe", "SKSE/Plugins/x/start.bat", "SKSE/setup.exe", "setup.exe");
        Assert.Equal(["SKSE/Plugins/x.dll", "SKSE/Plugins/x/Tools/Bauen.exe"], result.Files.Select(file => file.Target));
        Assert.Equal(3, result.Skipped.Count);
    }

    [Theory]
    [InlineData("tools/GenerateFNISforUsers.exe", "FNIS")]
    [InlineData("Nemesis_Engine/Nemesis Unlimited Behavior Engine.exe", "Nemesis")]
    [InlineData("CalienteTools/BodySlide/BodySlide.exe", "BodySlide")]
    [InlineData("WrapperVersion/d3dcompiler_46e.dll", "ENB")]
    [InlineData("innen.7z", "weitere Archive")]
    [InlineData("foto.jpg", "keine Skyrim-Mod")]
    public void Nicht_unterstuetzte_Archive_werden_erklaert(string path, string expected)
    {
        var result = Analyze("X.zip", path);
        Assert.False(result.CanImport);
        Assert.Contains(expected, result.Problem);
    }

    [Fact]
    public void Spielordner_ist_nur_fuer_SKSE_erreichbar()
    {
        var result = Analyze("X.zip", "textures/a.dds", "@game/SkyrimSE.txt");
        Assert.Equal(["textures/a.dds"], result.Files.Select(file => file.Target));
    }

    [Fact]
    public void Mehrere_Varianten_werden_nicht_geraten() =>
        Assert.Contains("mehrere Varianten", Analyze("X.zip", "2K/textures/a.dds", "4K/textures/a.dds").Problem);

    [Theory]
    [InlineData("Schöne_Mod-1234-1-2b-1600000000.zip", "Schöne Mod", "1.2b")]
    [InlineData("Schöne Mod-1234-2-0-1600000000 (1).zip", "Schöne Mod", "2.0")]
    [InlineData("Schöne Mod - v6.2 201 6.2.0 2026-11-21T21-35Z xDLPwUPQK.zip", "Schöne Mod - v6.2", "6.2.0")]
    [InlineData("Mod V3.4 SE.zip", "Mod V3.4 SE", null)]
    public void Version_kommt_nur_aus_dem_Nexus_Namen(string file, string name, string? version)
    {
        var result = Analyze(file, "textures/a.dds");
        Assert.Equal((name, version), (result.Name, result.Version));
    }

    [Fact]
    public void Angaben_aus_info_xml_haben_Vorrang()
    {
        var info = "<fomod><Name>Echt</Name><Version>3</Version><Author>Jemand</Author></fomod>";
        using var archive = ModArchive.Open(Zip(_temp, "X.zip", ("fomod/info.xml", Text(info)), ("textures/a.dds", Text("a"))));
        var result = ModAnalysis.Of(archive);
        Assert.Equal(("Echt", "3", "Jemand"), (result.Name, result.Version, result.Author));
        Assert.Single(result.Files);
    }

    [Theory]
    [InlineData("../textures/a.dds")]
    [InlineData("textures/../../a.dds")]
    [InlineData(@"textures\..\..\a.dds")]
    [InlineData("C:/textures/a.dds")]
    [InlineData("/textures/a.dds")]
    [InlineData("textures/a.dds:strom")]
    [InlineData("textures/NUL.dds")]
    [InlineData("textures/a.")]
    public void Unsichere_Pfade_werden_abgelehnt(string path) =>
        Assert.Throws<InvalidDataException>(() => Analyze("X.zip", "textures/ok.dds", path));

    [Fact]
    public void Doppelte_Dateien_und_Nichtarchive_werden_abgelehnt()
    {
        Assert.Throws<InvalidDataException>(() => Analyze("X.zip", "textures/a.dds", "Textures/A.dds"));
        var text = Path.Combine(_temp, "kein.zip");
        File.WriteAllText(text, "kein Archiv");
        Assert.Throws<InvalidDataException>(() => ModArchive.Open(text));
    }

    [Fact]
    public void Plugin_Kopf_nennt_Master()
    {
        var file = Path.Combine(_temp, "A.esp");
        File.WriteAllBytes(file, Plugin(true, "Skyrim.esm", "Größe.esp"));
        var plugin = ModPlugin.Read(file);
        Assert.True(plugin.IsMaster);
        Assert.Equal(["Skyrim.esm", "Größe.esp"], plugin.Masters);

        File.WriteAllText(file, "Unsinn, aber lang genug für einen Kopf");
        Assert.Throws<InvalidDataException>(() => ModPlugin.Read(file));
    }
}
