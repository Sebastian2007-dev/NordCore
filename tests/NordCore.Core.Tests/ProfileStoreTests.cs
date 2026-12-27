namespace NordCore.Core.Tests;

public sealed class ProfileStoreTests : IDisposable
{
    private const string SkyrimIni = "[General]\r\nsLanguage=GERMAN\r\nSLocalSavePath=Saves\\Alt\\\r\n";

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly string _root;
    private readonly string _ini;
    private readonly string _plugins;

    public ProfileStoreTests()
    {
        _root = Path.Combine(_temp, "profiles");
        _ini = Directory.CreateDirectory(Path.Combine(_temp, "ini")).FullName;
        _plugins = Directory.CreateDirectory(Path.Combine(_temp, "plugins")).FullName;
        File.WriteAllText(Path.Combine(_ini, "Skyrim.ini"), SkyrimIni);
        File.WriteAllText(Path.Combine(_ini, "SkyrimPrefs.ini"), "vanilla");
        File.WriteAllText(Path.Combine(_plugins, "Plugins.txt"), "# leer");
        File.WriteAllText(Path.Combine(_ini, "fremd.txt"), "fremd");
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private ProfileStore Open() => ProfileStore.Open(_root, _ini, _plugins);

    private string Live(string name) => File.ReadAllText(Path.Combine(_ini, name));

    [Fact]
    public void Erster_Start_uebernimmt_den_Stand_unveraendert()
    {
        var store = Open();
        Assert.Equal("Vanilla", store.Active.Name);
        Assert.False(store.HasOwnSaves(store.Active));
        Assert.Equal(SkyrimIni, Live("Skyrim.ini"));
    }

    [Fact]
    public void Wechsel_und_Rueckwechsel_stellen_alles_wieder_her()
    {
        var store = Open();
        var vanilla = store.Active;
        var mods = store.Create("Mit Mods");
        Assert.Equal(SkyrimIni, Live("Skyrim.ini"));

        store.Activate(mods);
        Assert.True(store.HasOwnSaves(mods));
        Assert.Contains($"NordCore-{mods.Id}", Live("Skyrim.ini"));
        File.WriteAllText(Path.Combine(_ini, "SkyrimPrefs.ini"), "mods");
        File.WriteAllText(Path.Combine(_ini, "SkyrimCustom.ini"), "nur mods");
        File.WriteAllText(Path.Combine(_plugins, "Plugins.txt"), "*Mod.esp");

        store = Open();
        Assert.Equal("Mit Mods", store.Active.Name);
        store.Activate(vanilla);
        Assert.Equal(SkyrimIni, Live("Skyrim.ini"));
        Assert.Equal("vanilla", Live("SkyrimPrefs.ini"));
        Assert.False(File.Exists(Path.Combine(_ini, "SkyrimCustom.ini")));
        Assert.Equal("# leer", File.ReadAllText(Path.Combine(_plugins, "Plugins.txt")));
        Assert.Equal("fremd", Live("fremd.txt"));

        store.Activate(mods);
        Assert.Equal("mods", Live("SkyrimPrefs.ini"));
        Assert.Equal("nur mods", Live("SkyrimCustom.ini"));
    }

    [Fact]
    public void Gescheiterter_Wechsel_behaelt_das_bisherige_Profil()
    {
        var store = Open();
        var mods = store.Create("Mit Mods");
        var locked = Path.Combine(_plugins, "Plugins.txt");
        File.SetAttributes(locked, FileAttributes.ReadOnly);
        try
        {
            // Auch das Zurücksetzen scheitert an der gesperrten Datei; der Wechsel bleibt vorgemerkt.
            Assert.ThrowsAny<Exception>(() => store.Activate(mods));
            Assert.ThrowsAny<Exception>(() => store.Activate(mods));
        }
        finally
        {
            File.SetAttributes(locked, FileAttributes.Normal);
        }

        store = Open();
        Assert.Equal("Vanilla", store.Active.Name);
        Assert.Equal(SkyrimIni, Live("Skyrim.ini"));
    }

    [Fact]
    public void Unterbrochener_Wechsel_wird_beim_Oeffnen_abgeschlossen()
    {
        var store = Open();
        var mods = store.Create("Mit Mods");
        var stateFile = Path.Combine(_root, "profiles.json");
        File.WriteAllText(stateFile, File.ReadAllText(stateFile).Replace("\"Pending\":null", $"\"Pending\":\"{mods.Id}\""));

        store = Open();
        Assert.Equal(mods.Id, store.Active.Id);
        Assert.Contains($"NordCore-{mods.Id}", Live("Skyrim.ini"));
    }

    [Fact]
    public void Unvollstaendiges_Profil_wird_abgelehnt_ohne_etwas_zu_aendern()
    {
        var store = Open();
        var mods = store.Create("Mit Mods");
        File.Delete(Path.Combine(_root, mods.Id, "SkyrimPrefs.ini"));

        Assert.Throws<InvalidDataException>(() => store.Activate(mods));
        Assert.Equal("Vanilla", store.Active.Name);
        Assert.Equal(SkyrimIni, Live("Skyrim.ini"));
    }

    [Fact]
    public void Loeschen_laesst_Spielstaende_liegen_und_schuetzt_das_aktive_Profil()
    {
        var store = Open();
        Assert.Throws<InvalidOperationException>(() => store.Delete(store.Active));

        var played = store.Create("Gespielt");
        var unused = store.Create("Unbenutzt");
        var save = Path.Combine(_ini, "Saves", $"NordCore-{played.Id}", "Save1.ess");
        File.WriteAllText(save, "");
        store.Delete(played);
        store.Delete(unused);

        Assert.Single(store.Profiles);
        Assert.True(File.Exists(save));
        Assert.False(Directory.Exists(Path.Combine(_ini, "Saves", $"NordCore-{unused.Id}")));
    }

    [Fact]
    public void Eigene_Spielstaende_lassen_sich_umkehren()
    {
        var store = Open();
        store.SetOwnSaves(store.Active, true);
        Assert.True(store.HasOwnSaves(store.Active));
        store.SetOwnSaves(store.Active, false);
        Assert.Equal(SkyrimIni, Live("Skyrim.ini"));
    }

    [Fact]
    public void Namen_werden_geprueft()
    {
        var store = Open();
        Assert.NotNull(store.CheckName("  "));
        Assert.NotNull(store.CheckName("vanilla"));
        Assert.NotNull(store.CheckName(new string('x', 41)));
        Assert.Null(store.CheckName("vanilla", store.Active));
        store.Rename(store.Active, " Original ");
        Assert.Equal("Original", Open().Active.Name);
    }

    [Theory]
    [InlineData("{ kaputt")]
    [InlineData("""{"Active":"../../x","Pending":null,"Profiles":[{"Id":"../../x","Name":"a","SharedSavePath":"b"}]}""")]
    public void Beschaedigte_Liste_wird_gemeldet_statt_ueberschrieben(string content)
    {
        Directory.CreateDirectory(_root);
        var file = Path.Combine(_root, "profiles.json");
        File.WriteAllText(file, content);
        Assert.Throws<InvalidDataException>(Open);
        Assert.Equal(content, File.ReadAllText(file));
    }
}
