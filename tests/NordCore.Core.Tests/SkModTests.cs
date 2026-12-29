using System.IO.Compression;
using Microsoft.Win32;
using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class SkModTests : IDisposable
{
    private const string Manifest = """{ "skmod": 1, "id": "test-mod", "name": "Test", "version": "1.2", "author": "Ich", "description": "Tut etwas.", "needs": ["skse", "andere-mod"] }""";

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private ModAnalysis Analyze(string name, params (string Path, byte[] Content)[] files)
    {
        using var archive = ModArchive.Open(Zip(_temp, name, files));
        return ModAnalysis.Of(archive);
    }

    private ModManager Manager(string name)
    {
        var root = Directory.CreateDirectory(Path.Combine(_temp, name)).FullName;
        Directory.CreateDirectory(Path.Combine(root, "game", "Data"));
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(root, "ini")).FullName, "Skyrim.ini"), "[General]\r\n");
        File.WriteAllText(Path.Combine(root, "ini", "SkyrimPrefs.ini"), "");
        return new ModManager(
            ProfileStore.Open(Path.Combine(root, "profiles"), Path.Combine(root, "ini"), Path.Combine(root, "plugins")),
            new ModLibrary(Path.Combine(root, "mods")),
            new ModDeployer(Path.Combine(root, "game"), Path.Combine(root, "deployed.json"), Path.Combine(root, "replaced")));
    }

    private static Mod Import(ModManager manager, string file)
    {
        using var archive = ModArchive.Open(file);
        var analysis = ModAnalysis.Of(archive);
        Assert.Null(analysis.Problem);
        return manager.Import(archive, analysis);
    }

    private static readonly byte[] Dll = File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "version.dll"));

    private string Renderer(string id, params (string, byte[])[] files)
    {
        Zip(_temp, id + ".skmod", [("mod.json", Text($$"""{ "skmod": 1, "id": "{{id}}", "name": "{{id}}" }""")), .. files]);
        return Path.Combine(_temp, id + ".skmod");
    }

    [Fact]
    public void Renderer_liegt_neben_dem_Spiel_und_es_gibt_nur_einen()
    {
        var manager = Manager("renderer");
        var game = Path.Combine(_temp, "renderer", "game");
        var first = Import(manager, Renderer("erster", ("renderer/d3d11.dll", Dll), ("renderer/dxgi.dll", Dll), ("renderer/erster.conf", Text("a = 1"))));
        Assert.Equal((true, false, false), (first.IsRenderer, first.IsEnb, first.IsTool));
        Assert.Contains("Quelle vertraust", Assert.Single(first.Hints));
        manager.SetEnabled(first, true);
        Assert.Equal(["d3d11.dll", "dxgi.dll", "erster.conf"], Directory.GetFiles(game).Select(Path.GetFileName).Order());

        var start = DateTime.UtcNow.AddHours(-1);
        var report = manager.EndPlay(start, start.AddSeconds(3), Path.Combine(_temp, "leer"));
        Assert.Equal((first.Id, true), (Assert.Single(report.Findings).ModId, report.Findings[0].Text.Contains("Grafikkarte")));
        Assert.Empty(manager.EndPlay(start, start.AddMinutes(10), Path.Combine(_temp, "leer")).Findings);

        var second = Import(manager, Renderer("zweiter", ("renderer/dxgi.dll", Dll)));
        manager.SetEnabled(second, true);
        Assert.Equal(["dxgi.dll"], Directory.GetFiles(game).Select(Path.GetFileName));

        // ENB sitzt an derselben Stelle.
        var enb = Import(manager, Zip(_temp, "enbseries_skyrimse_v0503.zip", ("WrapperVersion/d3d11.dll", Text("a")), ("WrapperVersion/d3dcompiler_46e.dll", Text("b"))));
        manager.SetEnabled(enb, true);
        Assert.Equal(["d3d11.dll", "d3dcompiler_46e.dll"], Directory.GetFiles(game).Select(Path.GetFileName).Order());
        manager.SetEnabled(second, true);
        manager.SetEnabled(second, false);
        Assert.Empty(Directory.GetFiles(game));
        Assert.DoesNotContain(manager.Mods, entry => entry.Enabled);

        // Weitergeben ergibt wieder dieselbe Mod.
        var copy = Path.Combine(_temp, "kopie.skmod");
        manager.CreatePackage(first, copy);
        using var zip = ZipFile.OpenRead(copy);
        Assert.Equal(["mod.json", "renderer/d3d11.dll", "renderer/dxgi.dll", "renderer/erster.conf"], zip.Entries.Select(entry => entry.FullName).Order());
    }

    [Fact]
    public void Falsche_Renderer_werden_erklaert()
    {
        ModAnalysis Of(params (string, byte[])[] files)
        {
            File.Delete(Path.Combine(_temp, "r.skmod"));
            using var archive = ModArchive.Open(Renderer("r", files));
            return ModAnalysis.Of(archive);
        }

        Assert.Contains("fehlt eine d3d11.dll", Of(("renderer/x64/d3d11.dll", Dll)).Problem);
        var small = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), "version.dll");
        Assert.Contains("64 Bit", Of(("renderer/d3d11.dll", File.ReadAllBytes(small))).Problem);
        Assert.Contains("64 Bit", Of(("renderer/d3d11.dll", Text("keine DLL"))).Problem);

        var result = Of(("renderer/dxgi.dll", Dll), ("renderer/SkyrimSE.exe", Dll), ("renderer/Data/a.dll", Dll), ("renderer/skse64_1_7_104.dll", Dll), ("renderer/shader/a.hlsl", Text("a")));
        Assert.Null(result.Problem);
        Assert.Equal(["NordCore/Mods/r/mod.json", "@game/dxgi.dll", "@game/shader/a.hlsl"], result.Files.Select(file => file.Target));
        Assert.Equal(3, result.Skipped.Count);
    }

    [Fact]
    public void Bildeffekte_und_Shader_brauchen_kein_Skript_und_ueberstehen_das_Umwandeln()
    {
        var file = Zip(_temp, "effekt.skmod", ("mod.json", Text("""{ "skmod": 1, "id": "e", "name": "E", "settings": { "strength": 0.5 } }""")),
            ("effects/warm.hlsl", Text("float4 effect(float2 uv) { return color(uv); }")), ("effects/teile/x.hlsl", Text("")), ("effects/bild.png", Text("")),
            ("shaders/nebel.0123456789abcdef.hlsl", Text("")), ("shaders/teile/x.hlsl", Text("")));
        var manager = Manager("eins");
        var mod = Import(manager, file);
        Assert.Equal(["NordCore/Mods/e/mod.json", "NordCore/Mods/e/effects/warm.hlsl", "NordCore/Mods/e/shaders/nebel.0123456789abcdef.hlsl"], mod.Files);
        Assert.True(SkMod.HasScripts(mod.Files));
        var saved = Path.Combine(_temp, "gespeichert.skmod");
        manager.CreatePackage(mod, saved);
        Assert.Equal(mod.Files.Order(), Import(Manager("zwei"), saved).Files.Order());
    }

    [Theory]
    [InlineData("a.skmod")]
    [InlineData("a.zip")]
    public void Inhalt_und_Angaben_werden_erkannt(string name)
    {
        var result = Analyze(name, ("mod.json", Text(Manifest)), ("icon.png", Text("i")), ("data/Test.esp", Plugin(false)), ("data/textures/a.dds", Text("a")),
            ("scripts/main.lua", Text("")), ("scripts/teile/b.lua", Text("")), ("liesmich.txt", Text("")));
        Assert.Null(result.Problem);
        Assert.Equal(("Test", "1.2", "Ich"), (result.Name, result.Version, result.Author));
        Assert.Equal(("test-mod", "Tut etwas."), (result.Package!.Id, result.Package.Description));
        Assert.Equal(["skse", "andere-mod"], result.Package.Needs);
        Assert.Equal(["NordCore/Mods/test-mod/mod.json", "NordCore/Mods/test-mod/icon.png", "Test.esp", "textures/a.dds",
            "NordCore/Mods/test-mod/main.lua", "NordCore/Mods/test-mod/teile/b.lua"], result.Files.Select(file => file.Target));
        Assert.Equal(["liesmich.txt"], result.Skipped);
        Assert.True(result.NeedsSkse);
        Assert.Empty(result.Hints);
    }

    [Theory]
    [InlineData("", "fehlt die Datei mod.json")]
    [InlineData("{ \"skmod\": 1,\n \"id\": \"a\"\n \"name\": \"b\" }", "Zeile 3")]
    [InlineData("""{ "id": "a", "name": "b" }""", "\"skmod\": 1")]
    [InlineData("""{ "skmod": 99, "id": "a", "name": "b" }""", "neuere Ausgabe")]
    [InlineData("""{ "skmod": 1, "id": "../boese", "name": "b" }""", "gültige „id“")]
    [InlineData("""{ "skmod": 1, "id": "a" }""", "„name“")]
    [InlineData("""{ "skmod": 1, "id": "a", "name": "b", "needs": "skse" }""", "„needs“")]
    public void Fehler_werden_erklaert(string manifest, string expected)
    {
        var files = new List<(string, byte[])> { ("data/textures/a.dds", Text("a")) };
        if (manifest.Length > 0)
        {
            files.Add(("mod.json", Text(manifest)));
        }

        Assert.Contains(expected, Analyze("a.skmod", [.. files]).Problem);
    }

    [Fact]
    public void Leere_Mods_werden_abgelehnt() => Assert.Contains("leer", Analyze("a.skmod", ("mod.json", Text(Manifest)), ("icon.png", Text("i"))).Problem);

    [Fact]
    public void Gewoehnliche_Mods_mit_mod_json_bleiben_gewoehnlich()
    {
        var result = Analyze("a.zip", ("mod.json", Text("""{ "name": "x" }""")), ("textures/a.dds", Text("a")));
        Assert.Null(result.Package);
        Assert.Equal(["textures/a.dds"], result.Files.Select(file => file.Target));
    }

    [Fact]
    public void Programme_und_fremde_Skripte_kommen_nicht_hinein()
    {
        var result = Analyze("a.skmod", ("mod.json", Text(Manifest)), ("data/setup.exe", Text("")), ("data/@game/x.dll", Text("")),
            ("data/NordCore/Mods/andere/main.lua", Text("")), ("data/SKSE/Plugins/NordCore.dll", Text("")), ("scripts/x.exe", Text("")), ("data/meshes/a.nif", Text("")));
        Assert.Equal(5, result.Skipped.Count);
        Assert.Equal(2, result.Files.Count);
    }

    [Fact]
    public void Umwandeln_und_wieder_importieren_ergibt_dieselbe_Mod()
    {
        var first = Manager("eins");
        var mod = Import(first, Zip(_temp, "Schöne Mod-12-1-0-1234567890.zip", ("Data/A.esp", Plugin(false)), ("Data/textures/a.dds", Text("a")), ("Data/SKSE/Plugins/a.dll", Text("d"))));
        var file = Path.Combine(_temp, "neu.skmod");
        first.CreatePackage(mod, file);

        var second = Manager("zwei");
        var package = Import(second, file);
        Assert.Equal(("Schöne Mod", "1.0", "schoene-mod"), (package.Name, package.Version, package.Package!.Id));
        Assert.Equal(["skse"], package.Package.Needs);
        Assert.Equal(mod.Files.Order(), package.Files.Where(path => !path.StartsWith("NordCore/")).Order());

        // Auch eine .skmod lässt sich wieder speichern, ohne dass sich etwas ändert.
        var again = Path.Combine(_temp, "nochmal.skmod");
        second.CreatePackage(package, again);
        Assert.Equal(Names(file), Names(again));
        Assert.Empty(Directory.GetFiles(_temp, "*.nordcore-tmp"));

        static List<string> Names(string path)
        {
            using var zip = ZipFile.OpenRead(path);
            return zip.Entries.Select(entry => entry.FullName).Order().ToList();
        }
    }

    [Fact]
    public void Fehlende_Voraussetzungen_werden_genannt()
    {
        var manager = Manager("eins");
        var mod = Import(manager, Zip(_temp, "a.skmod", ("mod.json", Text(Manifest)), ("data/textures/a.dds", Text("a"))));
        Assert.Equal(["andere-mod"], manager.MissingPackagesFor(mod.Package));
        var other = Import(manager, Zip(_temp, "b.skmod", ("mod.json", Text("""{ "skmod": 1, "id": "andere-mod", "name": "Andere" }""")), ("data/textures/b.dds", Text("b"))));
        Assert.Equal(["andere-mod"], manager.MissingPackagesFor(mod.Package));
        manager.SetEnabled(other, true);
        Assert.Empty(manager.MissingPackagesFor(mod.Package));
        Assert.Equal(other.Id, manager.FindPackage(new SkModInfo("andere-mod", null, []))!.Id);
    }

    [Fact]
    public void Doppelklick_wird_angemeldet_aber_niemandem_weggenommen()
    {
        var root = $@"Software\NordCore.Tests\{Guid.NewGuid():N}\";
        try
        {
            SkMod.Register(@"C:\Nord Core\NordCore.App.exe", root);
            Assert.Equal("\"C:\\Nord Core\\NordCore.App.exe\" \"%1\"", Value(@"NordCore.skmod\shell\open\command"));
            using (var key = Registry.CurrentUser.CreateSubKey(root + ".skmod"))
            {
                key.SetValue(null, "Anderes");
            }

            SkMod.Register(@"C:\neu.exe", root);
            Assert.Equal("Anderes", Value(".skmod"));
            Assert.DoesNotContain("neu.exe", Value(@"NordCore.skmod\shell\open\command"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(root.TrimEnd('\\'), throwOnMissingSubKey: false);
        }

        string? Value(string path) => Registry.GetValue($@"HKEY_CURRENT_USER\{root}{path}", null, null) as string;
    }
}
