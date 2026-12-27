using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class EnbTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly string _game;
    private readonly string _prefs;

    public EnbTests()
    {
        _game = Path.Combine(_temp, "game");
        Directory.CreateDirectory(Path.Combine(_game, "Data"));
        Directory.CreateDirectory(Path.Combine(_temp, "ini"));
        File.WriteAllText(Path.Combine(_temp, "ini", "Skyrim.ini"), "");
        _prefs = Path.Combine(_temp, "ini", "SkyrimPrefs.ini");
        File.WriteAllText(_prefs, "[Display]\r\nbUse64bitsHDRRenderTarget=0\r\n");
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private ModManager Open() => new(
        ProfileStore.Open(Path.Combine(_temp, "profiles"), Path.Combine(_temp, "ini"), Path.Combine(_temp, "plugins")),
        new ModLibrary(Path.Combine(_temp, "mods")),
        new ModDeployer(_game, Path.Combine(_temp, "deployed.json"), Path.Combine(_temp, "replaced")),
        prefsFile: _prefs);

    private string EnbZip(string name = "enbseries_skyrimse_v0505.zip") => Zip(_temp, name,
        ("WrapperVersion/d3d11.dll", Text(name)), ("WrapperVersion/d3dcompiler_46e.dll", Text("compiler")),
        ("WrapperVersion/enblocal.ini", Text("lokal")), ("WrapperVersion/enbseries.ini", Text("standard")),
        ("WrapperVersion/enbseries/enbbloom.fx", Text("bloom")), ("WrapperVersion/enbseries/fremd.dll", Text("x")),
        ("WrapperVersion/fremd.dll", Text("x")), ("InjectorVersion/ENBInjector.exe", Text("x")),
        ("InjectorVersion/d3dcompiler_46e.dll", Text("x")), ("InjectorVersion/enbseries.ini", Text("x")), ("readme_en.txt", Text("lies mich")));

    private string PresetZip() => Zip(_temp, "Schoen.zip",
        ("Schoen/enbseries.ini", Text("schoen")), ("Schoen/enbseries/enbeffect.fx", Text("effekt")), ("Schoen/enbseries/boese.exe", Text("x")),
        ("Schoen/SkyrimSE.exe", Text("x")), ("Schoen/steam_api64.dll", Text("x")), ("Schoen/Skyrim.ini", Text("x")), ("Schoen/Anleitung.txt", Text("x")),
        ("Schoen/Data/Schoen.esp", Plugin(false)), ("Schoen/Data/textures/sonne.dds", Text("sonne")));

    private static ModAnalysis Analyze(string file)
    {
        using var archive = ModArchive.Open(file);
        return ModAnalysis.Of(archive);
    }

    private static Mod Import(ModManager manager, string file)
    {
        using var archive = ModArchive.Open(file);
        return manager.Import(archive, ModAnalysis.Of(archive));
    }

    private string InGame(string file) => File.ReadAllText(Path.Combine(_game, file));

    private List<string> GameFiles() => Directory.EnumerateFiles(_game, "*", SearchOption.AllDirectories)
        .Select(file => Path.GetRelativePath(_game, file)).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void ENB_und_Preset_landen_neben_dem_Spiel_und_verschwinden_restlos()
    {
        var manager = Open();
        var preset = Import(manager, PresetZip());
        var enb = Import(manager, EnbZip());
        Assert.Equal(("ENBSeries", "0.505"), (enb.Name, enb.Version));
        Assert.True(preset.IsEnbPreset);
        Assert.Null(manager.ActiveEnb);

        manager.SetEnabled(enb, true);
        Assert.False(manager.HasEnbPreset);
        Assert.Equal("standard", InGame("enbseries.ini"));
        Assert.Equal(["d3d11.dll", "d3dcompiler_46e.dll", "enblocal.ini", "enbseries.ini", @"enbseries\enbbloom.fx"], GameFiles());

        // Das Preset gewinnt, obwohl es zuerst importiert wurde.
        manager.SetEnabled(preset, true);
        Assert.True(manager.HasEnbPreset);
        Assert.Equal(enb.Id, manager.ActiveEnb?.Id);
        Assert.Equal("schoen", InGame("enbseries.ini"));
        Assert.Equal(
            [@"Data\Schoen.esp", @"Data\textures\sonne.dds", "d3d11.dll", "d3dcompiler_46e.dll", "enblocal.ini", "enbseries.ini", @"enbseries\enbbloom.fx", @"enbseries\enbeffect.fx"],
            GameFiles());

        manager.SetEnabled(enb, false);
        manager.SetEnabled(preset, false);
        Assert.Equal([Path.Combine(_game, "Data")], Directory.EnumerateFileSystemEntries(_game));
    }

    [Fact]
    public void Fremdes_ENB_im_Spielordner_bleibt_unberuehrt()
    {
        File.WriteAllText(Path.Combine(_game, "d3d11.dll"), "eigenes");
        var manager = Open();
        var enb = Import(manager, EnbZip());
        Assert.Contains("d3d11.dll", Assert.Throws<InvalidDataException>(() => manager.SetEnabled(enb, true)).Message);
        Assert.Equal(["d3d11.dll"], GameFiles());
        Assert.Equal("eigenes", InGame("d3d11.dll"));
    }

    [Fact]
    public void Neues_ENB_loest_das_alte_ab()
    {
        var manager = Open();
        manager.SetEnabled(Import(manager, EnbZip("enbseries_skyrimse_v0499.zip")), true);
        var update = Import(manager, EnbZip());
        manager.SetEnabled(update, true);
        Assert.Equal(update.Id, Assert.Single(manager.Mods, entry => entry.Enabled).Mod.Id);
        Assert.Equal("enbseries_skyrimse_v0505.zip", InGame("d3d11.dll"));
    }

    [Fact]
    public void Unpassende_Archive_werden_abgelehnt()
    {
        Assert.Contains("nicht die Ausgabe", Analyze(EnbZip("enbseries_fallout4_v0505.zip")).Problem);
        Assert.Contains("mehrere Varianten", Analyze(Zip(_temp, "Zwei.zip", ("A/enbseries.ini", Text("a")), ("B/enbseries.ini", Text("b")))).Problem);
    }

    [Fact]
    public void Mod_mit_beiliegendem_Preset_bleibt_eine_gewoehnliche_Mod()
    {
        var analysis = Analyze(Zip(_temp, "Wetter.zip", ("Data/Wetter.esp", Plugin(false)), ("Optional/enbseries.ini", Text("a"))));
        Assert.Equal(["Wetter.esp"], analysis.Files.Select(file => file.Target));
    }

    [Fact]
    public void Download_wird_erkannt()
    {
        var downloads = Enb.Downloads(_temp);
        PresetZip();
        EnbZip("enbseries_fallout4_v0505.zip");
        Assert.Null(downloads.Find());
        var fitting = EnbZip();
        Assert.Equal(fitting, downloads.Find());
    }

    [Fact]
    public void Fehlende_Renderziele_werden_bemerkt()
    {
        Assert.True(Open().EnbNeedsRenderTargets);
        File.WriteAllText(_prefs, "[Display]\r\nbUse64bitsHDRRenderTarget=1\r\n");
        Assert.False(Open().EnbNeedsRenderTargets);
    }
}
