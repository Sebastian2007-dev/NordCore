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
