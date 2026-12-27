using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class AnimationBuilderTests : IDisposable
{
    private const string List = "meshes/actors/character/animations/Moebel/FNIS_Moebel_List.txt";
    private const string Master = "meshes/actors/character/behaviors/0_Master.hkx";

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly string _data;
    private readonly FakeTool _tool = new();
    private readonly ProfileStore _profiles;

    public AnimationBuilderTests()
    {
        _data = Directory.CreateDirectory(Path.Combine(_temp, "game", "Data")).FullName;
        var ini = Directory.CreateDirectory(Path.Combine(_temp, "ini")).FullName;
        File.WriteAllText(Path.Combine(ini, "Skyrim.ini"), "");
        File.WriteAllText(Path.Combine(ini, "SkyrimPrefs.ini"), "");
        _profiles = ProfileStore.Open(Path.Combine(_temp, "profiles"), ini, Directory.CreateDirectory(Path.Combine(_temp, "plugins")).FullName);
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    // Verhält sich wie Pandora: Es endet immer normal, nur das Protokoll zeigt den Erfolg.
    private sealed class FakeTool : IAnimationTool
    {
        public string Version => "1";
        public bool IsInstalled { get; set; } = true;
        public int Runs { get; private set; }
        public string Log { get; set; } = "INFO : Pandora Mod 1 : Pandora Base\nINFO : FNIS Mod 1 : Moebel\n";
        public List<string> Seen { get; private set; } = [];
        public string? ActiveMods { get; private set; }

        public void Run(string game, string output, CancellationToken cancel)
        {
            Runs++;
            Assert.True(File.Exists(Path.Combine(game, "SkyrimSE.exe")));
            var data = Path.Combine(game, "Data");
            Seen = Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(data, file).Replace('\\', '/')).Order().ToList();
            var active = Path.Combine(output, "Pandora_Engine", "ActiveMods.json");
            ActiveMods = File.Exists(active) ? File.ReadAllText(active) : null;
            void Put(string file, string text)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(output, file))!);
                File.WriteAllText(Path.Combine(output, file), text);
            }

            Put("Engine.log", Log);
            Put("Pandora_Engine/PreviousOutput.txt", "");
            Put("meshes/animationdatasinglefile.txt", "");
            Put(Master, $"erzeugt {Runs}");
        }
    }

    private ModManager Open() => new(
        _profiles, new ModLibrary(Path.Combine(_temp, "mods")),
        new ModDeployer(Path.Combine(_temp, "game"), Path.Combine(_temp, "deployed.json"), Path.Combine(_temp, "replaced")),
        null, new AnimationBuilder(Path.Combine(_temp, "generated"), _tool));

    private Mod Add(ModManager manager, string name, params string[] files)
    {
        using var archive = ModArchive.Open(Zip(_temp, name + ".zip", files.Select(file => (file, Text(name + file))).ToArray()));
        var mod = manager.Import(archive, ModAnalysis.Of(archive));
        manager.SetEnabled(mod, true);
        return mod;
    }

    private string DataFile(string path) => Path.Combine(_data, path);

    [Fact]
    public void Baut_nur_bei_Aenderungen_und_setzt_das_Ergebnis_ein()
    {
        var manager = Open();
        var mod = Add(manager, "A", List, Master, "textures/a.dds", "A.ini");
        Assert.True(manager.AnimationsOutdated);
        manager.Sync();
        Assert.Equal(0, _tool.Runs);

        manager.Sync(buildAnimations: true);
        Assert.Equal([List, Master], _tool.Seen);
        Assert.Equal("erzeugt 1", File.ReadAllText(DataFile(Master)));
        Assert.False(File.Exists(DataFile("Engine.log")));
        Assert.False(Directory.Exists(DataFile("Pandora_Engine")));
        Assert.Empty(manager.FailedAnimations);

        // Eine Mod ohne Animationen ändert nichts daran.
        Add(manager, "B", "textures/b.dds");
        Open().Sync(buildAnimations: true);
        Assert.Equal(1, _tool.Runs);

        manager.SetEnabled(mod, false);
        Assert.Equal(["textures/b.dds"], Directory.EnumerateFiles(_data, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(_data, file).Replace('\\', '/')));
        Assert.False(manager.AnimationsOutdated);
    }

    [Fact]
    public void Veraltetes_Ergebnis_wird_nicht_eingesetzt()
    {
        var manager = Open();
        Add(manager, "A", List);
        manager.Sync(buildAnimations: true);
        Add(manager, "B", "nemesis_engine/mod/bbb/info.ini");
        Assert.False(File.Exists(DataFile(Master)));

        _tool.Log = "Pandora Mod 1 : Pandora Base\nPandora Mod 2 : B\nFNIS Mod 1 : Moebel";
        manager.Sync(buildAnimations: true);
        Assert.Equal("erzeugt 2", File.ReadAllText(DataFile(Master)));
    }

    [Fact]
    public void Untere_Mod_bekommt_den_hoeheren_Rang()
    {
        var manager = Open();
        _tool.Log = "Pandora Mod 1 : a\nPandora Mod 2 : b\nPandora Mod 3 : Pandora Base";
        var a = Add(manager, "A", "nemesis_engine/mod/aaa/info.ini");
        Add(manager, "B", "pandora_engine/mod/bbb/info.xml");
        manager.Move(a, 1);
        manager.Sync(buildAnimations: true);
        Assert.Matches("(?s)\"code\": \"bbb\".*\"priority\": 1.*\"code\": \"aaa\".*\"priority\": 2", _tool.ActiveMods!);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Pandora Mod 1 : Pandora Base")]
    public void Fehlschlag_wird_erkannt_und_verhindert_den_Start(string log)
    {
        var manager = Open();
        Add(manager, "A", "nemesis_engine/mod/aaa/info.ini");
        _tool.Log = log;
        Assert.Throws<InvalidDataException>(() => manager.Sync(buildAnimations: true));
        Assert.True(manager.AnimationsOutdated);
        Assert.False(File.Exists(DataFile(Master)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_temp, "generated")));
    }

    [Fact]
    public void Ausgelassene_Animationen_werden_genannt()
    {
        var manager = Open();
        Add(manager, "A", List);
        _tool.Log = "Pandora Mod 1 : Pandora Base";
        manager.Sync(buildAnimations: true);
        Assert.Equal(["Moebel"], manager.FailedAnimations);
    }

    [Fact]
    public void Fehlendes_Werkzeug_wird_gemeldet()
    {
        _tool.IsInstalled = false;
        var manager = Open();
        Assert.Null(manager.MissingAnimationTool);
        Add(manager, "A", List);
        Assert.Same(_tool, manager.MissingAnimationTool);
        Assert.Contains("Pandora", Assert.Throws<InvalidDataException>(() => manager.Sync(buildAnimations: true)).Message);
        manager.Sync();
    }
}
