using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class PlayTests : IDisposable
{
    private static readonly DateTime Start = new(2020, 12, 28, 10, 0, 0, DateTimeKind.Utc);

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly string _saves;
    private readonly string _skse;
    private readonly ModManager _manager;

    public PlayTests()
    {
        Directory.CreateDirectory(Path.Combine(_temp, "game", "Data"));
        var ini = Directory.CreateDirectory(Path.Combine(_temp, "ini")).FullName;
        File.WriteAllText(Path.Combine(ini, "Skyrim.ini"), "");
        File.WriteAllText(Path.Combine(ini, "SkyrimPrefs.ini"), "");
        _saves = Directory.CreateDirectory(Path.Combine(ini, "Saves")).FullName;
        _skse = Directory.CreateDirectory(Path.Combine(ini, "SKSE")).FullName;
        _manager = new ModManager(
            ProfileStore.Open(Path.Combine(_temp, "profiles"), ini, Path.Combine(_temp, "plugins")),
            new ModLibrary(Path.Combine(_temp, "mods")),
            new ModDeployer(Path.Combine(_temp, "game"), Path.Combine(_temp, "deployed.json"), Path.Combine(_temp, "replaced")),
            savesRoot: Path.Combine(_temp, "backups"));
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private Mod Add(string name, bool enable, params (string, byte[])[] files)
    {
        using var archive = ModArchive.Open(Zip(_temp, name + ".zip", files));
        var mod = _manager.Import(archive, ModAnalysis.Of(archive));
        if (enable)
        {
            _manager.SetEnabled(mod, true);
        }

        return mod;
    }

    private void Save(string name, string content, int hour)
    {
        foreach (var type in new[] { ".ess", ".nordcore", ".skse" })
        {
            File.WriteAllText(Path.Combine(_saves, name + type), content);
            File.SetLastWriteTimeUtc(Path.Combine(_saves, name + type), Start.AddHours(hour));
        }
    }

    private void WriteLog(string name, string content)
    {
        File.WriteAllText(Path.Combine(_skse, name), content);
        File.SetLastWriteTimeUtc(Path.Combine(_skse, name), Start.AddMinutes(1));
    }

    [Fact]
    public void Sofort_beendetes_Spiel_zieht_keine_falschen_Schluesse()
    {
        Add("skse", true, ("skse64_1_7_104/skse64_loader.exe", Text("l")), ("skse64_1_7_104/skse64_1_7_104.dll", Text("d")));
        WriteLog("skse64.log", "");
        Assert.StartsWith("Skyrim wurde beendet, bevor", Assert.Single(_manager.EndPlay(Start, Start.AddSeconds(2), _skse).Findings).Text);
    }

    [Fact]
    public void SKSE_Protokoll_nennt_geladene_und_abgelehnte_Erweiterungen()
    {
        var log = SkseLog.Parse(new StringReader("""
            checking plugin cbp.dll
            loading plugin "CBPC"
            loading plugin "skee"
            plugin alt.dll (00000001 Alt (neu) 00010802) disabled, incompatible with current version of the game 0 (handle 0)
            plugin hilfe.dll (00000000  00000000) no version data 0 (handle 0)
            plugin lib.dll (00000000  00000000) couldn't load plugin 126 (handle 0)
            plugin cbp.dll (00000001 CBPC 00010802) loaded correctly (handle 1)
            init complete
            loading plugin "nach dem Start"
            """));
        Assert.Null(log.Interrupted);
        Assert.Equal(["alt.dll", "hilfe.dll", "lib.dll", "cbp.dll"], log.Plugins.Select(plugin => plugin.File));
        Assert.Contains("nicht für deine Skyrim-Version", log.Plugins[0].Problem);
        Assert.False(log.Plugins[1].HasVersionData);
        Assert.Contains("fehlt eine andere Datei", log.Plugins[2].Problem);
        Assert.Null(log.Plugins[3].Problem);

        Assert.Equal("skee", SkseLog.Parse(new StringReader("loading plugin \"CBPC\"\nloading plugin \"skee\"\n")).Interrupted);
    }

    [Fact]
    public void Absturzberichte_werden_gelesen()
    {
        var crash = CrashInfo.ParseReport("""
            Unhandled exception "EXCEPTION_ACCESS_VIOLATION" at 0x7FF7B68C1DAC skee64.dll+09A1DAC	call [rax+0x158]

            POSSIBLE RELEVANT OBJECTS:
            	RSP+130: (FormID 0x14) "Name" [0x00000014] ("Mod.esp") [0x00000014]
            CALL STACK ([P]robable / [S]tack scan):
            	[ 0][P] 0x7FFB95CAE8D7      hdt.dll+002E8D7
            	[ 1][P] 0x7FFB95CAE8D7      hdt.dll+002E8D8
            	[ 2][S] 0x7FFB95CAE8D7      rest.dll+002E8D7
            STACK:
            	[RSP+0 ] "Andere.esp"
            """.Split('\n').Select(line => line.TrimEnd('\r')));
        Assert.Equal("skee64.dll", crash.Module);
        Assert.Equal(["hdt.dll", "Mod.esp"], crash.Files);

        const string xml = "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><EventData><Data Name='AppName'>{0}</Data><Data>1.7.104.0</Data><Data>x</Data><Data Name='ModuleName'>cbp.dll</Data></EventData></Event>";
        Assert.Equal("cbp.dll", CrashInfo.ParseEvent(string.Format(xml, "SkyrimSE.exe"))?.Module);
        Assert.Null(CrashInfo.ParseEvent(string.Format(xml, "Anderes.exe")));
    }

    [Fact]
    public void Nach_einem_Absturz_nennt_der_Bericht_Verdaechtige_und_Aenderungen()
    {
        var old = Add("Alte Mod", true, ("Alt.esp", Plugin(false)));
        WriteLog("skse64.log", "init complete\n");
        Assert.Null(_manager.LastReport);
        Assert.False(_manager.EndPlay(Start, Start.AddMinutes(30), _skse).HasProblems);

        var added = Add("Neue Mod", true, ("SKSE/Plugins/neu.dll", Text("x")));
        WriteLog("crash-2020-12-28-10-01-00.log", "Unhandled exception \"X\" at 0x7FF7 neu.dll+09A\nREGISTERS:\n\tRAX (\"Alt.esp\")\n");
        var report = _manager.EndPlay(Start, Start.AddMinutes(2), _skse);
        Assert.True(report.Crashed);
        Assert.Equal([added.Id, old.Id, added.Id], report.Findings.Where(finding => finding.ModId is not null).Select(finding => finding.ModId));
        Assert.Contains("„Neue Mod“ abgestürzt", report.Findings[0].Text);
        Assert.Contains("neu oder geändert", report.Findings[2].Text);
        Assert.Equivalent(report, _manager.LastReport);

        // Der Absturz gilt nicht als guter Stand, die neue Mod bleibt verdächtig.
        _manager.SetEnabled(old, false);
        Assert.Contains(_manager.EndPlay(Start, Start.AddMinutes(2), _skse).Findings, finding => finding.Text.Contains("ausgeschaltet oder entfernt: „Alte Mod“"));
    }

    [Fact]
    public void Alte_Protokolle_zaehlen_nicht()
    {
        WriteLog("skse64.log", "loading plugin \"x\"\n");
        WriteLog("crash-2020-12-28-10-01-00.log", "Unhandled exception \"X\" at 0x7FF7 neu.dll+09A\n");
        Assert.False(_manager.EndPlay(Start.AddHours(1), Start.AddHours(2), _skse).Crashed);
        Assert.True(_manager.EndPlay(Start, Start.AddHours(2), _skse).Crashed);
        File.WriteAllText(Path.Combine(_temp, "profiles", Directory.GetDirectories(Path.Combine(_temp, "profiles")).Select(Path.GetFileName).Single()!, "play.json"), "kaputt");
        Assert.Null(_manager.LastReport);
    }

    [Fact]
    public void Vor_dem_Start_werden_Spielstaende_nur_nach_Aenderungen_gesichert()
    {
        for (var i = 0; i < 12; i++)
        {
            Save($"Save{i}", "alt", i);
        }

        File.WriteAllText(Path.Combine(_saves, "steam_autocloud.vdf"), "x");
        Assert.Null(_manager.BeginPlay());
        Assert.Empty(_manager.Saves!.List());

        var mod = Add("Mod", true, ("textures/a.dds", Text("a")));
        Assert.Null(_manager.BeginPlay());
        var backup = Assert.Single(_manager.Saves.List());
        Assert.Equal((SaveBackups.MaxSaves, 30), (backup.Saves, backup.Files.Count));
        Assert.DoesNotContain(backup.Files, file => file.Name is "Save0.ess" or "Save1.ess");

        Save("Save12", "neu", 12);
        _manager.BeginPlay();
        Assert.Single(_manager.Saves.List());
        _manager.SetEnabled(mod, false);
        _manager.BeginPlay();
        Assert.Equal(2, _manager.Saves.List().Count);
    }

    [Fact]
    public void Zurueckholen_sichert_zuerst_was_es_ersetzt()
    {
        var saves = _manager.Saves!;
        Assert.Null(saves.Create(_saves, "leer"));
        Save("Quicksave", "gut", 1);
        var backup = saves.Create(_saves, "eins")!;
        Assert.Null(saves.Create(_saves, "gleich"));

        Save("Quicksave", "schlecht", 2);
        Save("Neu", "neu", 3);
        Assert.Equal(["Quicksave.ess", "Quicksave.nordcore", "Quicksave.skse"], SaveBackups.Replaced(backup, _saves));
        saves.Restore(backup, _saves);
        Assert.Equal("gut", File.ReadAllText(Path.Combine(_saves, "Quicksave.ess")));
        Assert.Equal("neu", File.ReadAllText(Path.Combine(_saves, "Neu.ess")));
        Assert.Empty(SaveBackups.Replaced(backup, _saves));

        var before = saves.List()[0];
        Assert.Equal("Vor dem Zurückholen", before.Reason);
        saves.Restore(before, _saves);
        Assert.Equal("schlecht", File.ReadAllText(Path.Combine(_saves, "Quicksave.ess")));

        for (var i = 0; i < 12; i++)
        {
            Save("Quicksave", $"Stand {i}", 10 + i);
            saves.Create(_saves, "viele");
        }

        Assert.Equal(SaveBackups.MaxBackups, saves.List().Count);
        Assert.Empty(Directory.GetFiles(_saves, "*.nordcore-tmp"));
    }

    [Fact]
    public void Eigene_Regeln_gelten_je_Profil_und_gehen_nicht_gegen_Master()
    {
        Add("Eins", true, ("A.esp", Plugin(false)));
        Add("Zwei", true, ("B.esp", Plugin(false)));
        Add("Drei", true, ("C.esp", Plugin(false, "B.esp")), ("M.esm", Plugin(true)));
        Assert.Equal(["M.esm", "A.esp", "B.esp", "C.esp"], _manager.Order.Plugins);

        var rule = new OwnOrderRule("A.esp", "C.esp");
        _manager.AddOwnRule(rule);
        Assert.Equal(["M.esm", "B.esp", "C.esp", "A.esp"], _manager.Order.Plugins);
        Assert.False(_manager.Order.HasRules);

        foreach (var impossible in new OwnOrderRule[] { new("B.esp", "C.esp"), new("M.esm", "A.esp"), new("C.esp", "A.esp") })
        {
            Assert.Contains("geht nicht", Assert.Throws<InvalidDataException>(() => _manager.AddOwnRule(impossible)).Message);
        }

        Assert.Equal([rule], _manager.OwnRules);
        _manager.RemoveOwnRule(rule);
        Assert.Equal(["M.esm", "A.esp", "B.esp", "C.esp"], _manager.Order.Plugins);
    }

    [Fact]
    public void Fehlende_Mods_werden_in_der_Ablage_gefunden()
    {
        var needing = Add("Aufsatz", false, ("Aufsatz.esp", Plugin(false, "Basis.esm", "Fremd.esm")));
        Assert.Equal(["Basis.esm", "Fremd.esm"], _manager.MissingFor(needing).Select(item => item.File.File));
        var basis = Add("Basis", false, ("Basis.esm", Plugin(true)));
        Assert.Equal([basis, null], _manager.MissingFor(needing).Select(item => item.Imported));
        _manager.SetEnabled(basis, true);
        Assert.Equal(["Fremd.esm"], _manager.MissingFor(needing).Select(item => item.File.File));
    }
}
