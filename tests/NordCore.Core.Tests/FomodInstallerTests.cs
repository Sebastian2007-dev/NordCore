using System.Text;

namespace NordCore.Core.Tests;

public sealed class FomodInstallerTests : IDisposable
{
    private static readonly ModAnalysis Basis = new("Datei", "1", null, null, [], [], []);

    private readonly string _folder = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly Dictionary<string, FomodFileState> _states = new(StringComparer.OrdinalIgnoreCase);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Put(params string[] files)
    {
        foreach (var file in files)
        {
            var path = Path.Combine(_folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, file);
        }
    }

    private FomodInstaller Load(string content, Encoding? encoding = null, string root = "", string declaration = "")
    {
        Put($"{root}fomod/ModuleConfig.xml");
        File.WriteAllText(Path.Combine(_folder, root, "fomod", "ModuleConfig.xml"), $"{declaration}<config>{content}</config>", encoding ?? Encoding.UTF8);
        return FomodInstaller.Load(_folder, file => _states.GetValueOrDefault(file), new Version(1, 7, 104));
    }

    private static string Step(string name, string groups, string visible = "") =>
        $"""<installStep name="{name}">{visible}<optionalFileGroups order="Explicit">{groups}</optionalFileGroups></installStep>""";

    private static string Group(string type, params string[] options) =>
        $"""<group name="G" type="{type}"><plugins order="Explicit">{string.Concat(options)}</plugins></group>""";

    private static string Option(string name, string type = "Optional", string extra = "") =>
        $"""<plugin name="{name}"><description> Text </description>{extra}<typeDescriptor><type name="{type}"/></typeDescriptor></plugin>""";

    private static string Steps(params string[] steps) => $"""<installSteps order="Explicit">{string.Concat(steps)}</installSteps>""";

    private static string Files(string source, string target = "", int priority = 0) =>
        $"""<files><folder source="{source}" destination="{target}" priority="{priority}"/></files>""";

    private static Dictionary<string, string> Resolve(FomodInstaller installer) =>
        installer.Resolve(Basis).Files.ToDictionary(file => file.Target, file => file.Source);

    [Fact]
    public void Auswahl_bestimmt_Dateien_und_spaetere_Seiten()
    {
        Put("Mod/basis/textures/a.dds", "Mod/blau/textures/a.dds", "Mod/extra/meshes/b.nif", "Mod/fomod/Blau.PNG", "Mod/spaet/scripts/s.pex");
        var installer = Load(
            """<moduleName>Echter Name</moduleName><requiredInstallFiles><folder source="basis" destination=""/></requiredInstallFiles>"""
            + Steps(
                Step("Eins", Group("SelectExactlyOne",
                    Option("Rot"),
                    Option("Blau", "Recommended", """<image path="FOMOD\blau.png"/><conditionFlags><flag name="farbe">blau</flag></conditionFlags>""" + Files("blau")))),
                Step("Zwei", Group("SelectAny", Option("Extra", "Optional", Files("extra"))),
                    """<visible><flagDependency flag="farbe" value="blau"/></visible>"""))
            + """<conditionalFileInstalls><patterns><pattern><dependencies operator="And"><flagDependency flag="farbe" value="blau"/></dependencies><files><file source="spaet\scripts\s.pex" destination="scripts\"/></files></pattern></patterns></conditionalFileInstalls>""",
            root: "Mod/");

        var first = installer.VisibleSteps.Single();
        installer.Enter(first);
        var (red, blue) = (first.Groups[0].Options[0], first.Groups[0].Options[1]);
        Assert.True(installer.IsSelected(blue));
        Assert.Equal("Text", blue.Description);
        Assert.True(File.Exists(blue.ImageFile));

        var second = installer.VisibleSteps[1];
        installer.Enter(second);
        installer.Toggle(second.Groups[0], second.Groups[0].Options[0]);
        var result = installer.Resolve(Basis);
        Assert.Equal("Echter Name", result.Name);
        Assert.Equal(["G: Blau", "G: Extra"], result.Choices);
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["textures/a.dds"] = "Mod/blau/textures/a.dds",
                ["meshes/b.nif"] = "Mod/extra/meshes/b.nif",
                ["scripts/s.pex"] = "Mod/spaet/scripts/s.pex",
            },
            Resolve(installer));

        // Zurück und anders entscheiden: Die zweite Seite samt Auswahl zählt nicht mehr.
        installer.Toggle(first.Groups[0], red);
        Assert.False(installer.IsSelected(blue));
        Assert.Single(installer.VisibleSteps);
        Assert.Equal(["Mod/basis/textures/a.dds"], Resolve(installer).Values);
    }

    [Fact]
    public void Gruppen_halten_ihre_Regeln_ein()
    {
        var installer = Load(Steps(Step("S",
            Group("SelectExactlyOne", Option("A", "NotUsable"), Option("B"), Option("C"))
            + Group("SelectAtMostOne", Option("D"), Option("E"))
            + Group("SelectAtLeastOne", Option("F"), Option("G"))
            + Group("SelectAll", Option("H"))
            + Group("SelectAny", Option("I", "Required"), Option("J")))));
        var step = installer.VisibleSteps.Single();
        installer.Enter(step);
        string Selected() => string.Concat(step.Groups.SelectMany(group => group.Options).Where(installer.IsSelected).Select(option => option.Name));
        void Toggle(int group, int option) => installer.Toggle(step.Groups[group], step.Groups[group].Options[option]);
        Assert.Equal("BFHI", Selected());

        Toggle(0, 0);
        Toggle(0, 2);
        Toggle(0, 2);
        Toggle(1, 0);
        Toggle(1, 1);
        Toggle(3, 0);
        Toggle(4, 0);
        Assert.Equal("CEFHI", Selected());
        Assert.Null(installer.Check(step));

        Toggle(2, 0);
        Assert.Contains("noch etwas", installer.Check(step));
        installer.Enter(step);
        Assert.Equal("CEHI", Selected());
    }

    [Theory]
    [InlineData("")]
    [InlineData("Root")]
    public void ENB_Presets_landen_neben_dem_Spiel(string target)
    {
        Put("enb/enbseries.ini", "enb/enbseries/effekt.fx", "enb/liesmich.txt", "enb/SkyrimSE.exe", "mod/textures/a.dds", "mod/Mod.esp");
        var files = Resolve(Load($"""<requiredInstallFiles><folder source="enb" destination="{target}"/><folder source="mod" destination=""/></requiredInstallFiles>"""));
        Assert.Equal(["@game/enbseries.ini", "@game/enbseries/effekt.fx", "Mod.esp", "textures/a.dds"], files.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Prioritaet_gewinnt_vor_Reihenfolge()
    {
        Put("hoch/textures/a.dds", "tief/textures/a.dds");
        var installer = Load(Steps(Step("S", Group("SelectAll", Option("A", extra: Files("hoch", priority: 5)), Option("B", extra: Files("tief"))))));
        installer.Enter(installer.VisibleSteps[0]);
        Assert.Equal("hoch/textures/a.dds", Resolve(installer)["textures/a.dds"]);
    }

    [Fact]
    public void Vorschlaege_richten_sich_nach_installierten_Mods()
    {
        const string Config = """
            <plugin name="Patch"><typeDescriptor><dependencyType><defaultType name="NotUsable"/><patterns><pattern>
            <dependencies operator="Or"><fileDependency file="Data\Andere.esp" state="Active"/><fileDependency file="Dritte.esp" state="Active"/></dependencies>
            <type name="Recommended"/></pattern></patterns></dependencyType></typeDescriptor></plugin>
            """;
        FomodInstaller installer = Load(Steps(Step("S", Group("SelectAny", Config))));
        installer.Enter(installer.VisibleSteps[0]);
        Assert.False(installer.IsSelected(installer.VisibleSteps[0].Groups[0].Options[0]));

        _states["Dritte.esp"] = FomodFileState.Active;
        installer = Load(Steps(Step("S", Group("SelectAny", Config))));
        installer.Enter(installer.VisibleSteps[0]);
        Assert.True(installer.IsSelected(installer.VisibleSteps[0].Groups[0].Options[0]));
    }

    [Fact]
    public void Programme_werden_ausgelassen_und_Ausbrueche_abgelehnt()
    {
        Put("a/setup.exe", "a/textures/a.dds");
        var installer = Load("""<requiredInstallFiles><folder source="a" destination="Data"/></requiredInstallFiles>""".Replace("\"Data\"", "\"Data\\\""));
        // Ziel "Data" meint den Data-Ordner selbst, nicht Data\Data.
        Assert.Equal(["textures/a.dds"], Resolve(installer).Keys);

        installer = Load("""<requiredInstallFiles><folder source="a" destination="..\.."/></requiredInstallFiles>""");
        Assert.Throws<InvalidDataException>(() => installer.Resolve(Basis));
        installer = Load("""<requiredInstallFiles><folder source="fehlt" destination=""/></requiredInstallFiles>""");
        Assert.Throws<InvalidDataException>(() => installer.Resolve(Basis));
    }

    [Fact]
    public void Kodierungen_und_kaputte_Dateien()
    {
        const string Utf16 = """<?xml version="1.0" encoding="utf-16"?>""";
        Assert.Equal("Größe", Load("<moduleName>Größe</moduleName>", Encoding.Unicode, declaration: Utf16).Name);
        Assert.Equal("Größe", Load("<moduleName>Größe</moduleName>", new UTF8Encoding(false), declaration: Utf16).Name);
        Assert.Throws<InvalidDataException>(() => Load("<offen>"));
        Assert.Throws<InvalidDataException>(() => Load("""<moduleDependencies><fileDependency file="Fehlt.esm" state="Active"/></moduleDependencies>"""));
    }

    [Fact]
    public void Fruehere_Auswahl_ist_vorgegeben()
    {
        var config = Steps(Step("S", Group("SelectAny",
            Option("A, B", "Optional", Files("x")), Option("A", "Recommended"), Option("C"), Option("D", "Recommended"))));
        Put("x/textures/a.dds");
        var installer = Load(config);
        installer.Preselect(["Andere: C", "G: A, B, C"]);
        installer.Enter(installer.VisibleSteps[0]);
        Assert.Equal(["A, B", "C"], installer.VisibleSteps[0].Groups[0].Options.Where(installer.IsSelected).Select(option => option.Name));
        Assert.Equal(["G: A, B, C"], installer.Resolve(Basis).Choices);

        // Passt die alte Auswahl nicht mehr, gelten die Empfehlungen.
        installer = Load(config);
        installer.Preselect(["G: C, Gibt es nicht mehr"]);
        installer.Enter(installer.VisibleSteps[0]);
        Assert.Equal(["A", "D"], installer.VisibleSteps[0].Groups[0].Options.Where(installer.IsSelected).Select(option => option.Name));
    }
}
