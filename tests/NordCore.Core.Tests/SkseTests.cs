using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class SkseTests : IDisposable
{
    private static readonly Version Game = new(1, 7, 104, 0);

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly string _game;

    public SkseTests()
    {
        _game = Path.Combine(_temp, "game");
        Directory.CreateDirectory(Path.Combine(_game, "Data"));
        Directory.CreateDirectory(Path.Combine(_temp, "ini"));
        File.WriteAllText(Path.Combine(_temp, "ini", "Skyrim.ini"), "");
        File.WriteAllText(Path.Combine(_temp, "ini", "SkyrimPrefs.ini"), "");
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private ModManager Open(Version game) => new(
        ProfileStore.Open(Path.Combine(_temp, "profiles"), Path.Combine(_temp, "ini"), Path.Combine(_temp, "plugins")),
        new ModLibrary(Path.Combine(_temp, "mods")),
        new ModDeployer(_game, Path.Combine(_temp, "deployed.json"), Path.Combine(_temp, "replaced")),
        game);

    private string SkseZip(string version, string runtime) => Zip(
        Directory.CreateDirectory(Path.Combine(_temp, "downloads")).FullName, $"skse64_{version}.zip",
        ($"skse64_{version}/skse64_loader.exe", Text(version)),
        ($"skse64_{version}/skse64_{runtime}.dll", Text(runtime)),
        ($"skse64_{version}/Data/Scripts/actor.pex", Text("skript")),
        ($"skse64_{version}/src/skse64.sln", Text("quelle")),
        ($"skse64_{version}/skse64_readme.txt", Text("lies mich")));

    private static Mod Import(ModManager manager, string file)
    {
        using var archive = ModArchive.Open(file);
        return manager.Import(archive, ModAnalysis.Of(archive));
    }

    private List<string> GameFiles() => Directory.EnumerateFileSystemEntries(_game, "*", SearchOption.AllDirectories)
        .Select(file => Path.GetRelativePath(_game, file)).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void SKSE_landet_neben_dem_Spiel_und_verschwindet_restlos()
    {
        var manager = Open(Game);
        var skse = Import(manager, SkseZip("2_03_01", "1_7_104"));
        Assert.Equal(("SKSE", "2.3.1"), (skse.Name, skse.Version));
        Assert.Null(manager.ActiveSkse);

        manager.SetEnabled(skse, true);
        Assert.Equal(skse.Id, Open(Game).ActiveSkse?.Id);
        Assert.Equal(
            ["Data", @"Data\Scripts", @"Data\Scripts\actor.pex", "skse64_1_7_104.dll", "skse64_loader.exe"], GameFiles());

        manager.SetEnabled(skse, false);
        Assert.Equal(["Data"], GameFiles());
    }

    [Fact]
    public void Verschieben_ueberspringt_Werkzeuge()
    {
        var manager = Open(Game);
        var first = Import(manager, Zip(_temp, "Eins.zip", ("textures/1.dds", Text("1"))));
        var skse = Import(manager, SkseZip("2_03_01", "1_7_104"));
        var second = Import(manager, Zip(_temp, "Zwei.zip", ("textures/2.dds", Text("2"))));
        Assert.True(skse.IsTool);

        manager.Move(first, -1);
        Assert.Equal([skse.Id, first.Id, second.Id], manager.Mods.Select(entry => entry.Mod.Id));
        manager.Move(skse, 1);
        Assert.Equal([first.Id, skse.Id, second.Id], manager.Mods.Select(entry => entry.Mod.Id));
        manager.Move(second, -1);
        Assert.Equal([second.Id, first.Id, skse.Id], manager.Mods.Select(entry => entry.Mod.Id));
    }

    [Fact]
    public void Unpassendes_SKSE_wird_nicht_aktiviert()
    {
        var manager = Open(Game);
        var skse = Import(manager, SkseZip("2_02_06", "1_6_1170"));
        Assert.Contains("passt nicht", Assert.Throws<InvalidDataException>(() => manager.SetEnabled(skse, true)).Message);
        Assert.Equal(["Data"], GameFiles());
    }

    [Fact]
    public void Nach_einem_Spielupdate_loest_das_neue_SKSE_das_alte_ab()
    {
        var before = Open(new Version(1, 6, 1170, 0));
        before.SetEnabled(Import(before, SkseZip("2_02_06", "1_6_1170")), true);

        var manager = Open(Game);
        Assert.Null(manager.ActiveSkse);
        Assert.Contains("passt nicht", Assert.Throws<InvalidDataException>(() => manager.Sync()).Message);

        var update = Import(manager, SkseZip("2_03_01", "1_7_104"));
        manager.SetEnabled(update, true);
        manager.Sync();
        Assert.Equal(update.Id, manager.Mods.Single(entry => entry.Enabled).Mod.Id);
        Assert.False(File.Exists(Path.Combine(_game, "skse64_1_6_1170.dll")));
        Assert.Equal("2_03_01", File.ReadAllText(Path.Combine(_game, "skse64_loader.exe")));
    }

    [Fact]
    public void Download_wird_erst_erkannt_wenn_er_passt()
    {
        var folder = Path.Combine(_temp, "downloads");
        var downloads = new SkseDownloads(folder, Game);
        Assert.Null(downloads.Find());

        SkseZip("2_02_06", "1_6_1170");
        File.WriteAllText(Path.Combine(folder, "skse-unfertig.7z"), "");
        Assert.Null(downloads.Find());

        var fitting = SkseZip("2_03_01", "1_7_104");
        Assert.Equal(fitting, downloads.Find());
    }
}
