using System.Xml.Linq;
using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class BodyBuilderTests : IDisposable
{
    private const string Slide = "CalienteTools/BodySlide/";
    private const string Body = "meshes/koerper/femalebody_1.nif";

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly string _data;
    private readonly FakeTool _tool;
    private readonly ProfileStore _profiles;

    public BodyBuilderTests()
    {
        _data = Directory.CreateDirectory(Path.Combine(_temp, "game", "Data")).FullName;
        var ini = Directory.CreateDirectory(Path.Combine(_temp, "ini")).FullName;
        File.WriteAllText(Path.Combine(ini, "Skyrim.ini"), "");
        File.WriteAllText(Path.Combine(ini, "SkyrimPrefs.ini"), "");
        _profiles = ProfileStore.Open(Path.Combine(_temp, "profiles"), ini, Directory.CreateDirectory(Path.Combine(_temp, "plugins")).FullName);
        _tool = new FakeTool { Folder = Directory.CreateDirectory(Path.Combine(_temp, "tool")).FullName };
        File.WriteAllText(Path.Combine(_tool.Folder, "Config.xml"), "<Config><TargetGame>-1</TargetGame><Language>7</Language></Config>");
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private sealed class FakeTool : IBodyTool
    {
        public bool IsInstalled { get; set; } = true;
        public string Version => "6.2";
        public required string Folder { get; init; }
        public string Log { get; set; } = "All command-line build sets processed successfully!";
        public int Runs { get; private set; }
        public List<string> Arguments { get; private set; } = [];
        public XElement? Config { get; private set; }
        public List<string> Outfits { get; private set; } = [];

        public void Run(string folder, IReadOnlyList<string> arguments, CancellationToken cancel)
        {
            Runs++;
            Arguments = [.. arguments];
            Config = XElement.Load(Path.Combine(folder, "Config.xml"));
            Outfits = XElement.Load(Path.Combine(folder, "SliderGroups", "NordCore.xml")).Descendants("Member").Select(member => member.Attribute("name")!.Value).ToList();
            Assert.True(File.Exists(Path.Combine(folder, "SliderPresets", "P.xml")));
            File.WriteAllText(Path.Combine(folder, "Log_BS.txt"), Log);
            var file = Path.Combine(arguments[arguments.ToList().IndexOf("--targetdir") + 1], Body);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, $"gebaut {Runs}");
        }
    }

    private ModManager Open() => new(
        _profiles, new ModLibrary(Path.Combine(_temp, "mods")),
        new ModDeployer(Path.Combine(_temp, "game"), Path.Combine(_temp, "deployed.json"), Path.Combine(_temp, "replaced")),
        null, null, new BodyBuilder(Path.Combine(_temp, "generated"), _tool));

    private Mod AddBody(ModManager manager)
    {
        static string Set(string name, string output) =>
            $"""<SliderSet name="{name}"><DataFolder>K</DataFolder><SourceFile>{(name == "Tot" ? "fehlt" : "da")}.nif</SourceFile><OutputPath>meshes\koerper</OutputPath><OutputFile GenWeights="true">{output}</OutputFile></SliderSet>""";
        using var archive = ModArchive.Open(Zip(_temp, "Koerper.zip",
            (Slide + "SliderPresets/P.xml", Text("""<SliderPresets><Preset name="Rund" set="A"><Group name="G"/></Preset><Preset name="Schmal"><Group name="G"/><Group name="Mit, Komma"/></Preset><Preset name="Ohne Gruppe"/></SliderPresets>""")),
            (Slide + "SliderGroups/G.xml", Text("""<SliderGroups><Group name="G"><Member name="A"/><Member name="B"/><Member name="C"/><Member name="C (HDT)"/></Group></SliderGroups>""")),
            (Slide + "SliderSets/S.osp", Text($"<SliderSetInfo>{Set("A", "femalebody")}{Set("B", "femalebody")}{Set("C (HDT)", "femalehands")}{Set("C", "femalehands")}{Set("Fremd", "femalehands")}{Set("Lose", "neu")}{Set("Tot", "tot")}{Set("Lose fertig", "fertig")}</SliderSetInfo>")),
            (Slide + "SliderSets/Kaputt.osp", Text("<offen>")),
            (Slide + "ShapeData/K/da.nif", Text("x")), ("meshes/koerper/fertig_0.nif", Text("fertig")), (Body, Text("aus der Mod"))));
        var mod = manager.Import(archive, ModAnalysis.Of(archive));
        manager.SetEnabled(mod, true);
        return mod;
    }

    private string InGame => File.ReadAllText(Path.Combine(_data, Body));

    [Fact]
    public void Liest_Formen_und_findet_mehrfache_Ausfuehrungen()
    {
        var manager = Open();
        Assert.False(manager.HasBodies);
        AddBody(manager);
        Assert.True(manager.HasBodies);

        var catalog = manager.ReadBodies();
        Assert.Equal(["Rund", "Schmal"], catalog.Presets.Select(preset => preset.Name));
        Assert.Equal(["G", "Mit, Komma"], catalog.Presets[1].Groups);
        var variant = Assert.Single(catalog.VariantsOf(catalog.Presets[0], false));
        Assert.Equal(@"meshes\koerper\femalebody", variant.Output);
        Assert.Equal(["A", "B"], variant.Outfits);
    }

    [Fact]
    public void Baut_die_gewaehlte_Form_nur_bei_Aenderungen()
    {
        var manager = Open();
        var mod = AddBody(manager);
        manager.Sync(build: true);
        Assert.Equal(0, _tool.Runs);

        manager.SetBody(new BodyChoice("Rund", new() { [@"meshes\koerper\femalebody"] = "B" }));
        Assert.True(manager.BodyOutdated);
        Assert.Equal("aus der Mod", InGame);

        manager.Sync(build: true);
        Open().Sync(build: true);
        Assert.Equal(1, _tool.Runs);
        Assert.Equal("gebaut 1", InGame);
        Assert.Equal("Rund", _tool.Arguments[_tool.Arguments.IndexOf("--preset") + 1]);
        Assert.Contains("--quiet", _tool.Arguments);
        Assert.Equal("4", _tool.Config!.Element("TargetGame")!.Value);
        Assert.Equal("7", _tool.Config.Element("Language")!.Value);
        // Ohne Gruppe ist nur gebaut, was sonst fehlen würde.
        Assert.Equal(["B", "C", "Lose"], _tool.Outfits);
        Assert.Equal("aus der Mod", File.ReadAllText(Path.Combine(_temp, "mods", mod.Id, "files", Body)));

        manager.SetBody(new BodyChoice("Schmal", []));
        Assert.Equal("aus der Mod", InGame);
        manager.Sync(build: true);
        Assert.Equal("gebaut 2", InGame);

        manager.SetBody(null);
        Assert.Equal("aus der Mod", InGame);
        manager.SetEnabled(mod, false);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_data));
    }

    [Fact]
    public void Physik_waehlt_ueberall_die_passende_Fassung()
    {
        var manager = Open();
        AddBody(manager);
        var catalog = manager.ReadBodies();
        var preset = catalog.Presets[0];
        Assert.True(catalog.HasPhysics(preset));
        Assert.Equal(["A", "C", "Lose"], catalog.OutfitsOf(preset, new BodyChoice(preset.Name, [])));
        Assert.Equal(["A", "C (HDT)", "Lose"], catalog.OutfitsOf(preset, new BodyChoice(preset.Name, [], Physics: true)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Aufsatz_gewinnt_gegen_den_Grundkoerper_auch_wenn_er_zuerst_da_war(bool physics)
    {
        var manager = Open();
        using (var archive = ModArchive.Open(Zip(_temp, "Aufsatz.zip",
            (Slide + "SliderGroups/X.xml", Text("""<SliderGroups><Group name="G"><Member name="Z 3BA"/></Group></SliderGroups>""")),
            (Slide + "SliderSets/X.osp", Text("""<SliderSetInfo><SliderSet name="Z 3BA"><DataFolder>X</DataFolder><SourceFile>x.nif</SourceFile><OutputPath>meshes/koerper</OutputPath><OutputFile>femalehands</OutputFile></SliderSet></SliderSetInfo>""")),
            (Slide + "ShapeData/X/x.nif", Text("x")))))
        {
            manager.SetEnabled(manager.Import(archive, ModAnalysis.Of(archive)), true);
        }

        Assert.True(manager.NeedsBodies);
        Assert.False(manager.HasBodies);

        var body = AddBody(manager);
        Assert.Equal(body.Id, manager.Mods[0].Mod.Id);
        var catalog = manager.ReadBodies();
        Assert.Contains("Z 3BA", catalog.OutfitsOf(catalog.Presets[0], new BodyChoice("Rund", [], physics)));
        Assert.Equal(["Z 3BA", physics ? "C (HDT)" : "C"], catalog.VariantsOf(catalog.Presets[0], physics).Single(v => v.Output.EndsWith("hands")).Outfits);
    }

    [Fact]
    public void Kopiertes_Profil_uebernimmt_die_Form()
    {
        var manager = Open();
        AddBody(manager);
        manager.SetBody(new BodyChoice("Rund", []));
        _profiles.Activate(_profiles.Create("Zweites"));
        Assert.Equal("Rund", Open().Body?.Preset);
    }

    [Fact]
    public void Einzelne_Fehler_werden_genannt_ein_Abbruch_verhindert_den_Start()
    {
        var manager = Open();
        AddBody(manager);
        manager.SetBody(new BodyChoice("Rund", []));
        _tool.Log = "";
        Assert.Throws<InvalidDataException>(() => manager.Sync(build: true));
        Assert.Equal("aus der Mod", InGame);

        _tool.Log = "x: Failed to build 'Alte Rüstung': fehlt";
        manager.Sync(build: true);
        Assert.Equal(["Alte Rüstung"], manager.FailedBodies);

        manager.SetBody(new BodyChoice("Verschwunden", []));
        Assert.Contains("Verschwunden", Assert.Throws<InvalidDataException>(() => manager.Sync(build: true)).Message);

        manager.SetBody(new BodyChoice("Schmal", []));
        _tool.IsInstalled = false;
        Assert.Contains("BodySlide", Assert.Throws<InvalidDataException>(() => manager.Sync(build: true)).Message);
    }

    [Fact]
    public void Falsches_Archiv_wird_nicht_eingerichtet()
    {
        var tool = new BodySlideTool(Path.Combine(_temp, "bs"));
        Assert.Throws<InvalidDataException>(() => tool.Install(Zip(_temp, "x.zip", ("a.txt", Text("a")))));
        // Ohne Versionsangabe ist es sicher nicht das echte Programm.
        Assert.Throws<InvalidDataException>(() => tool.Install(Zip(_temp, "y.zip", (Slide + "BodySlide.exe", Text("a")))));
        Assert.False(tool.IsInstalled);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_temp, "bs")));
    }
}
