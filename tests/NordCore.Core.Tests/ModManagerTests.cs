using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class ModManagerTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly string _data;
    private readonly string _plugins;
    private readonly List<string> _vanilla;

    public ModManagerTests()
    {
        _data = Directory.CreateDirectory(Path.Combine(_temp, "game", "Data")).FullName;
        Directory.CreateDirectory(Path.Combine(_data, "Video"));
        File.WriteAllText(Path.Combine(_data, "Skyrim.esm"), "original");
        _plugins = Path.Combine(_temp, "plugins", "Plugins.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(_plugins)!);
        File.WriteAllText(_plugins, "# Kommentar\r\n*Fremd.esp\r\n");
        var ini = Directory.CreateDirectory(Path.Combine(_temp, "ini")).FullName;
        File.WriteAllText(Path.Combine(ini, "Skyrim.ini"), "[General]\r\n");
        File.WriteAllText(Path.Combine(ini, "SkyrimPrefs.ini"), "");
        _vanilla = DataContent();
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private ProfileStore Profiles() =>
        ProfileStore.Open(Path.Combine(_temp, "profiles"), Path.Combine(_temp, "ini"), Path.Combine(_temp, "plugins"));

    private string StateFile => Path.Combine(_temp, "deployed.json");

    private string Replaced => Path.Combine(_temp, "replaced");

    private ModManager Open(ProfileStore? profiles = null) => new(
        profiles ?? Profiles(),
        new ModLibrary(Path.Combine(_temp, "mods")),
        new ModDeployer(Path.Combine(_temp, "game"), StateFile, Replaced));

    private Mod Import(ModManager manager, string name, params (string Path, byte[] Content)[] files)
    {
        using var archive = ModArchive.Open(Zip(_temp, name + ".zip", files));
        return manager.Import(archive, ModAnalysis.Of(archive));
    }

    private List<string> DataContent() =>
        Directory.EnumerateFileSystemEntries(_data, "*", SearchOption.AllDirectories).Order().ToList();

    private string Data(string path) => File.ReadAllText(Path.Combine(_data, path));

    [Fact]
    public void Aktivieren_und_Deaktivieren_hinterlaesst_nichts()
    {
        var manager = Open();
        var mod = Import(manager, "A", ("A.esp", Plugin(false, "Skyrim.esm")), ("textures/tief/a.dds", Text("a")), ("Video/a.bik", Text("v")));
        Assert.Equal(_vanilla, DataContent());

        manager.SetEnabled(mod, true);
        Assert.Equal("a", Data("textures/tief/a.dds"));
        Assert.Equal("# Kommentar\r\n*Fremd.esp\r\n*A.esp\r\n", File.ReadAllText(_plugins));

        manager = Open();
        Assert.True(manager.Mods.Single().Enabled);
        manager.SetEnabled(manager.Mods[0].Mod, false);
        Assert.Equal(_vanilla, DataContent());
        Assert.Equal("# Kommentar\r\n*Fremd.esp\r\n", File.ReadAllText(_plugins));
    }

    [Fact]
    public void Entfernen_loescht_auch_die_Ablage()
    {
        var manager = Open();
        var mod = Import(manager, "A", ("textures/a.dds", Text("a")));
        manager.SetEnabled(mod, true);
        manager.Remove(mod);
        Assert.Equal(_vanilla, DataContent());
        Assert.Empty(Open().Mods);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_temp, "mods")));
        Assert.True(File.Exists(Path.Combine(_temp, "A.zip")));
    }

    [Fact]
    public void Fremde_Dateien_werden_nie_ueberschrieben()
    {
        Directory.CreateDirectory(Path.Combine(_data, "textures"));
        File.WriteAllText(Path.Combine(_data, "textures", "a.dds"), "fremd");
        var before = DataContent();
        var manager = Open();
        var mod = Import(manager, "A", ("textures/a.dds", Text("mod")), ("textures/b.dds", Text("mod")));

        var error = Assert.Throws<InvalidDataException>(() => manager.SetEnabled(mod, true));
        Assert.Contains("textures/a.dds", error.Message);
        Assert.False(manager.Mods.Single().Enabled);
        Assert.Equal("fremd", Data("textures/a.dds"));
        Assert.Equal(before, DataContent());
    }

    [Fact]
    public void Untere_Mod_gewinnt_und_gibt_die_Datei_wieder_frei()
    {
        var manager = Open();
        var a = Import(manager, "A", ("textures/x.dds", Text("von A")));
        var b = Import(manager, "B", ("Textures/X.dds", Text("von B")));
        manager.SetEnabled(a, true);
        manager.SetEnabled(b, true);
        Assert.Equal("von B", Data("textures/x.dds"));
        Assert.Equal((b, 1, false), manager.ConflictsOf(a).Single());

        manager.Move(b, -1);
        Assert.Equal("von A", Data("textures/x.dds"));
        manager.SetEnabled(a, false);
        Assert.Equal("von B", Data("textures/x.dds"));
        manager.SetEnabled(b, false);
        Assert.Equal(_vanilla, DataContent());
        Assert.False(Directory.Exists(Replaced));
    }

    [Fact]
    public void Fehlende_Master_verhindern_das_Aktivieren()
    {
        var manager = Open();
        var patch = Import(manager, "Patch", ("Patch.esp", Plugin(false, "Skyrim.esm", "Basis.esp")));
        Assert.Contains("Basis.esp", Assert.Throws<InvalidDataException>(() => manager.SetEnabled(patch, true)).Message);
        Assert.Equal(_vanilla, DataContent());

        // Basis steht in der Liste hinter Patch, muss aber vorher geladen werden.
        var basis = Import(manager, "Basis", ("Basis.esp", Plugin(false)));
        manager.SetEnabled(basis, true);
        manager.SetEnabled(patch, true);
        Assert.EndsWith("*Basis.esp\r\n*Patch.esp\r\n", File.ReadAllText(_plugins));
        Assert.Throws<InvalidDataException>(() => manager.SetEnabled(basis, false));
        Assert.Throws<InvalidDataException>(() => manager.Remove(basis));
        Assert.True(File.Exists(Path.Combine(_data, "Basis.esp")));
    }

    [Fact]
    public void Importierte_Abhaengigkeiten_werden_mit_eingeschaltet()
    {
        var manager = Open();
        var basis = Import(manager, "Basis", ("Basis.esp", Plugin(false)));
        var mitte = Import(manager, "Mitte", ("Mitte.esp", Plugin(false, "Basis.esp")));
        var andere = Import(manager, "Andere", ("Andere.esp", Plugin(false)));
        var patch = Import(manager, "Patch", ("Patch.esp", Plugin(false, "Skyrim.esm", "mitte.esp")));

        Assert.Equal([mitte, basis], manager.SetEnabled(patch, true));
        Assert.False(manager.Mods.Single(entry => entry.Mod == andere).Enabled);
        Assert.EndsWith("*Basis.esp\r\n*Mitte.esp\r\n*Patch.esp\r\n", File.ReadAllText(_plugins));
        Assert.Empty(manager.SetEnabled(andere, true));

        // Fehlt auf einer Stufe etwas ganz, bleibt alles, wie es war.
        manager.SetEnabled(patch, false);
        manager.SetEnabled(mitte, false);
        manager.Remove(basis);
        Assert.Contains("Basis.esp", Assert.Throws<InvalidDataException>(() => manager.SetEnabled(patch, true)).Message);
        Assert.Equal([andere], manager.Mods.Where(entry => entry.Enabled).Select(entry => entry.Mod));
    }

    [Fact]
    public void Profile_haben_eigene_Mods()
    {
        var profiles = Profiles();
        var vanilla = profiles.Active;
        var manager = Open(profiles);
        var mod = Import(manager, "A", ("A.esp", Plugin(false)));
        profiles.Activate(profiles.Create("Mit Mods"));
        manager.Sync();
        manager.SetEnabled(mod, true);
        Assert.Empty(manager.OtherProfilesUsing(mod));

        profiles.Activate(vanilla);
        manager.Sync();
        Assert.Equal(_vanilla, DataContent());
        Assert.DoesNotContain("A.esp", File.ReadAllText(_plugins));
        Assert.Equal(["Mit Mods"], manager.OtherProfilesUsing(mod));

        // Im anderen Profil steht das Plugin noch in der gesicherten Liste.
        manager.Remove(mod);
        profiles.Activate(profiles.Profiles[1]);
        manager.Sync();
        Assert.Equal("# Kommentar\r\n*Fremd.esp\r\n", File.ReadAllText(_plugins));
    }

    [Fact]
    public void Kopiertes_Profil_uebernimmt_die_aktiven_Mods()
    {
        var profiles = Profiles();
        var manager = Open(profiles);
        manager.SetEnabled(Import(manager, "A", ("A.esp", Plugin(false))), true);
        profiles.Activate(profiles.Create("Kopie"));
        manager.Sync();
        Assert.True(manager.Mods.Single().Enabled);
        Assert.EndsWith("*A.esp\r\n", File.ReadAllText(_plugins));
    }

    [Fact]
    public void Im_neuen_Profil_sind_alle_Mods_aus_und_die_alten_bleiben_an()
    {
        var profiles = Profiles();
        var vanilla = profiles.Active;
        var manager = Open(profiles);
        manager.SetEnabled(Import(manager, "A", ("A.esp", Plugin(false))), true);
        var tool = Import(manager, "Adressen", ("SKSE/Plugins/versionlib-1-6-1170-0.bin", Text("a")));
        Assert.True(tool.IsTool);
        manager.SetEnabled(tool, true);

        profiles.Activate(manager.CreateProfile("Neu"));
        manager.Sync();
        Assert.Equal([tool.Name], manager.Mods.Where(entry => entry.Enabled).Select(entry => entry.Mod.Name));
        Assert.DoesNotContain("A.esp", File.ReadAllText(_plugins));
        Assert.False(File.Exists(Path.Combine(_data, "A.esp")));

        profiles.Activate(vanilla);
        manager.Sync();
        Assert.All(manager.Mods, entry => Assert.True(entry.Enabled));
        Assert.EndsWith("*A.esp\r\n", File.ReadAllText(_plugins));
    }

    [Fact]
    public void Veraenderte_Dateien_werden_gesichert_statt_geloescht()
    {
        var manager = Open();
        var mod = Import(manager, "A", ("SKSE/Plugins/a.ini", Text("alt")));
        manager.SetEnabled(mod, true);
        File.WriteAllText(Path.Combine(_data, "SKSE", "Plugins", "a.ini"), "vom Nutzer angepasst");
        manager.Sync();
        Assert.Equal("vom Nutzer angepasst", Data("SKSE/Plugins/a.ini"));

        manager.SetEnabled(mod, false);
        Assert.Equal(_vanilla, DataContent());
        var saved = Directory.GetFiles(Replaced, "a.ini", SearchOption.AllDirectories).Single();
        Assert.Equal("vom Nutzer angepasst", File.ReadAllText(saved));
        manager.SetEnabled(mod, true);
        Assert.Equal("alt", Data("SKSE/Plugins/a.ini"));
    }

    [Fact]
    public void Gesperrte_Datei_fuehrt_zum_alten_Stand_zurueck()
    {
        var manager = Open();
        var a = Import(manager, "A", ("textures/a.dds", Text("a")), ("textures/b.txt", Text("b")));
        manager.SetEnabled(a, true);
        using (File.Open(Path.Combine(_data, "textures", "b.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<Exception>(() => manager.SetEnabled(a, false));
            Assert.True(manager.Mods.Single().Enabled);
        }

        // Der nächste Abgleich vollendet die Wiederherstellung.
        manager = Open();
        manager.Sync();
        Assert.Equal(("a", "b"), (Data("textures/a.dds"), Data("textures/b.txt")));
        manager.SetEnabled(manager.Mods[0].Mod, false);
        Assert.Equal(_vanilla, DataContent());
    }

    [Fact]
    public void Abgebrochener_Import_hinterlaesst_nichts()
    {
        var manager = Open();
        using var archive = ModArchive.Open(Zip(_temp, "A.zip", ("textures/a.dds", Text("a")), ("Kaputt.esp", Text("kein Plugin"))));
        var analysis = ModAnalysis.Of(archive);
        Assert.Throws<InvalidDataException>(() => manager.Import(archive, analysis));
        Assert.ThrowsAny<OperationCanceledException>(() => manager.Import(archive, analysis, null, new CancellationToken(true)));
        Assert.Empty(manager.Mods);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_temp, "mods")));
    }

    [Fact]
    public void Dasselbe_Archiv_wird_nur_einmal_importiert()
    {
        var manager = Open();
        Import(manager, "A", ("textures/a.dds", Text("a")));
        using var archive = ModArchive.Open(Path.Combine(_temp, "A.zip"));
        Assert.Contains("schon importiert", Assert.Throws<InvalidDataException>(() => manager.Import(archive, ModAnalysis.Of(archive))).Message);
    }

    [Fact]
    public void Beschaedigtes_Archiv_wird_erkannt()
    {
        var file = Path.Combine(_temp, "A.zip");
        using (var zip = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Create))
        {
            using var stream = zip.CreateEntry("textures/a.dds", System.IO.Compression.CompressionLevel.NoCompression).Open();
            stream.Write(Text("EINDEUTIG"));
        }

        var bytes = File.ReadAllBytes(file);
        bytes[bytes.AsSpan().IndexOf("EINDEUTIG"u8)] = (byte)'X';
        File.WriteAllBytes(file, bytes);
        using var archive = ModArchive.Open(file);
        Assert.Throws<InvalidDataException>(() => Open().Import(archive, ModAnalysis.Of(archive)));
    }

    [Fact]
    public void Manipuliertes_Verzeichnis_loescht_nichts_ausserhalb()
    {
        File.WriteAllText(StateFile, """{"Pending":false,"Files":[{"Target":"../SkyrimSE.exe","ModId":"x","Size":1,"Modified":"2026-01-01"}],"Folders":[]}""");
        Assert.Throws<InvalidDataException>(() => Open().Sync());
    }

    [Fact]
    public void Mod_mit_Auswahl_wird_nur_mit_den_gewaehlten_Dateien_importiert()
    {
        const string Config = """
            <config><requiredInstallFiles><file source="a.dds" destination="textures\eins.dds"/><file source="a.dds" destination="textures\zwei.dds"/></requiredInstallFiles>
            <installSteps><installStep name="S"><optionalFileGroups><group name="Wahl" type="SelectAny"><plugins>
            <plugin name="Ja"><files><file source="b.dds" destination="textures\b.dds"/></files></plugin>
            </plugins></group></optionalFileGroups></installStep></installSteps></config>
            """;
        var manager = Open();
        using var archive = ModArchive.Open(Zip(_temp, "A.zip", ("fomod/ModuleConfig.xml", Text(Config)), ("a.dds", Text("a")), ("b.dds", Text("b"))));
        var analysis = ModAnalysis.Of(archive);
        Assert.True(analysis.HasInstaller);
        using (var unpacked = manager.Unpack(archive))
        {
            var mod = manager.Import(unpacked, manager.OpenInstaller(unpacked).Resolve(analysis));
            manager.SetEnabled(mod, true);
        }

        Assert.Equal(("a", "a"), (Data("textures/eins.dds"), Data("textures/zwei.dds")));
        Assert.False(File.Exists(Path.Combine(_data, "textures", "b.dds")));
        Assert.Single(Directory.EnumerateFileSystemEntries(Path.Combine(_temp, "mods")));
        Assert.Contains("schon importiert", Assert.Throws<InvalidDataException>(() => manager.Unpack(archive)).Message);
    }

    [Fact]
    public void Ohne_Mods_bleibt_alles_unberuehrt()
    {
        var before = File.GetLastWriteTimeUtc(_plugins);
        Open().Sync();
        Assert.Equal(_vanilla, DataContent());
        Assert.Equal(before, File.GetLastWriteTimeUtc(_plugins));
        Assert.False(File.Exists(StateFile));
    }

    private Mod Reinstall(ModManager manager, Mod mod, string name, params (string Path, byte[] Content)[] files)
    {
        using var archive = ModArchive.Open(Zip(_temp, name + ".zip", files));
        return manager.Reinstall(mod, archive, ModAnalysis.Of(archive));
    }

    [Fact]
    public void Neu_installieren_behaelt_Platz_und_Schalter()
    {
        var manager = Open();
        var a = Import(manager, "A", ("textures/a.dds", Text("alt")), ("textures/weg.dds", Text("weg")));
        var b = Import(manager, "B", ("textures/b.dds", Text("b")));
        manager.SetEnabled(a, true);
        manager.SetEnabled(b, true);

        var next = Reinstall(manager, a, "A2", ("textures/a.dds", Text("neu")), ("A.esp", Plugin(false, "Skyrim.esm")));
        Assert.Equal([(a.Id, true), (b.Id, true)], manager.Mods.Select(entry => (entry.Mod.Id, entry.Enabled)));
        Assert.Equal("neu", Data("textures/a.dds"));
        Assert.False(File.Exists(Path.Combine(_data, "textures", "weg.dds")));
        Assert.Contains("*A.esp", File.ReadAllText(_plugins));
        Assert.Equal("A2.zip", next.ArchiveName);

        // Auch nach dem Neuladen und mit demselben Archiv noch einmal.
        manager = Open();
        using (var archive = ModArchive.Open(Path.Combine(_temp, "A2.zip")))
        {
            Assert.Equal(2, manager.Reinstall(manager.Mods[0].Mod, archive, ModAnalysis.Of(archive)).Revision);
        }

        manager.SetEnabled(manager.Mods[0].Mod, false);
        manager.SetEnabled(manager.Mods[1].Mod, false);
        Assert.Equal(_vanilla, DataContent());
        Assert.Equal(2, Directory.GetDirectories(Path.Combine(_temp, "mods")).Length);
    }

    [Fact]
    public void Neu_installieren_repariert_beschaedigte_Ablage()
    {
        var manager = Open();
        var mod = Import(manager, "A", ("textures/a.dds", Text("gut")));
        File.Delete(Path.Combine(_temp, "mods", mod.Id, "files", "textures", "a.dds"));
        using var archive = ModArchive.Open(Path.Combine(_temp, "A.zip"));
        manager.SetEnabled(manager.Reinstall(mod, archive, ModAnalysis.Of(archive)), true);
        Assert.Equal("gut", Data("textures/a.dds"));
    }

    [Fact]
    public void Gescheiterte_Neuinstallation_laesst_die_alte_Mod_bestehen()
    {
        File.WriteAllText(Path.Combine(_data, "Fremd.ini"), "fremd");
        var manager = Open();
        var mod = Import(manager, "A", ("textures/a.dds", Text("alt")));
        manager.SetEnabled(mod, true);

        Assert.Throws<InvalidDataException>(() => Reinstall(manager, mod, "Master", ("A.esp", Plugin(false, "Fehlt.esm"))));
        Assert.Throws<InvalidDataException>(() => Reinstall(manager, mod, "Fremd", ("Fremd.ini", Text("mod")), ("textures/a.dds", Text("neu"))));
        Assert.Throws<InvalidDataException>(() => Reinstall(manager, mod, "Skse", ("x/skse64_loader.exe", Text("x"))));

        Assert.Equal(mod, manager.Mods.Single().Mod);
        Assert.Equal("alt", Data("textures/a.dds"));
        Assert.Equal("fremd", Data("Fremd.ini"));
        Assert.True(Open().Mods.Single().Enabled);
        Assert.Single(Directory.GetDirectories(Path.Combine(_temp, "mods")));
    }

    [Fact]
    public void Unterbrochenes_Ersetzen_stellt_die_alte_Mod_wieder_her()
    {
        var mod = Import(Open(), "A", ("textures/a.dds", Text("a")));
        var folder = Path.Combine(_temp, "mods", mod.Id);
        Directory.Move(folder, Path.Combine(_temp, "mods", ".old-" + mod.Id));
        Assert.Equal(mod.Id, Open().Mods.Single().Mod.Id);
        Assert.True(Directory.Exists(folder));
    }
}
