using System.Numerics;
using System.Text;
using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class CustomAnimationsTests : IDisposable
{
    private const string Folder = "meshes/actors/character/";
    private const string Moves = Folder + "behaviors/mt_behavior.hkx";
    private const string Manifest = """{ "skmod": 1, "id": "demo", "name": "Demo" }""";
    private const string Nod = """{ "id": "Nod", "poses": [ { "at": 0 }, { "at": 1, "Head": [90, 0, 0], "move": [0, 0, 8] }, { "at": 2 } ] }""";
    private const string Hello = """{ "id": "Hello", "like": "IdleWave", "loop": true, "speed": 0.5 }""";

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly string _data;

    public CustomAnimationsTests()
    {
        _data = Directory.CreateDirectory(Path.Combine(_temp, "game", "Data")).FullName;
        File.WriteAllBytes(Path.Combine(_data, "Skyrim - Animations.bsa"), FakeGame.Archive(
            ("meshes\\actors\\character\\animations\\idlewave.hkx", Text("Winken")),
            ("meshes\\actors\\character\\animations\\male\\mt_idle.hkx", Idle()),
            ("meshes\\actors\\character\\character assets\\skeleton.hkx", Skeleton()),
            ("meshes\\actors\\character\\behaviors\\mt_behavior.hkx", Behavior()),
            ("meshes\\actors\\character\\behaviors\\0_master.hkx", Events("Start", "IdleWave")),
            ("meshes\\actors\\character\\characters\\defaultmale.hkx", Character()),
            ("meshes\\actors\\character\\characters female\\defaultfemale.hkx", Character())));
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    // Jeder Knochen hängt am vorherigen, so dreht sich beim Kopf alles danach mit.
    private static string[] Bones()
    {
        string[] sides = ["L", "R"];
        return ["NPC Root [Root]", "NPC COM [COM ]", "NPC Pelvis [Pelv]", "NPC Spine [Spn0]", "NPC Spine2 [Spn2]", "NPC Neck [Neck]", "NPC Head [Head]",
            .. sides.SelectMany(side => (string[])
            [
                $"NPC {side} Clavicle [{side}Clv]", $"NPC {side} UpperArm [{side}Uar]", $"NPC {side} Forearm [{side}Lar]", $"NPC {side} Hand [{side}Hnd]",
                $"NPC {side} Thigh [{side}Thg]", $"NPC {side} Calf [{side}Clf]", $"NPC {side} Foot [{side}ft ]",
                .. from finger in Enumerable.Range(1, 4) from joint in Enumerable.Range(0, 3) select $"NPC {side} Finger{finger}{joint} [{side}F{finger}{joint}]",
            ])];
    }

    private static BoneTransform[] Rest() => Bones().Select((_, index) =>
        new BoneTransform(new Vector3(0, index, 2), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, index == 3 ? MathF.PI / 2 : 0), Vector3.One)).ToArray();

    private static byte[] Skeleton()
    {
        var file = new FakeGame.Havok();
        var skeleton = file.Add("hkaSkeleton", 120);
        var bones = Bones();
        var parents = file.List(skeleton + 24, 2, bones.Length);
        for (var i = 0; i < bones.Length; i += 2)
        {
            file.Set(parents + (i * 2), ((i - 1) & 0xFFFF) | (i << 16));
        }

        var list = file.List(skeleton + 40, 16, bones.Length);
        for (var i = 0; i < bones.Length; i++)
        {
            file.Text(list + (i * 16), bones[i]);
        }

        file.Add("hkpUnbekannt", 16);
        return file.Write();
    }

    private static byte[] Idle()
    {
        HavokObject New(string type) => new(HavokClasses.All[type]);
        void Set(HavokObject target, string name, object value) => target.Values[SplineAnimation.Index(target, name)] = value;
        var animation = New("hkaSplineCompressedAnimation");
        SplineAnimation.Fill(animation, [Rest(), Rest()], 1);
        var binding = New("hkaAnimationBinding");
        Set(binding, "animation", animation);
        var container = New("hkaAnimationContainer");
        Set(container, "animations", new object?[] { animation });
        Set(container, "bindings", new object?[] { binding });
        var root = New("hkRootLevelContainer");
        var variant = new HavokObject(root.Type.Members[0].Struct!);
        variant.Values[2] = container;
        root.Values[0] = new object?[] { variant };
        return HavokPackfile.Write(root);
    }

    private static void AddEvents(FakeGame.Havok file, params string[] events)
    {
        file.Texts(file.Add("hkbBehaviorGraphStringData", 80) + 16, events);
        file.List(file.Add("hkbBehaviorGraphData", 200) + 64, 4, events.Length);
    }

    private static byte[] Events(params string[] events)
    {
        var file = new FakeGame.Havok();
        AddEvents(file, events);
        return file.Write();
    }

    private static byte[] Character()
    {
        var file = new FakeGame.Havok();
        file.Texts(file.Add("hkbCharacterStringData", 200) + 48, "Animations\\IdleWave.hkx");
        return file.Write();
    }

    // Ein Automat mit dem Winken als einzigem Zustand und dem Weg dorthin.
    private static byte[] Behavior(string state = "IdleWave")
    {
        var file = new FakeGame.Havok();
        AddEvents(file, "Start", "Stop", "IdleWave");
        var machine = file.Add("hkbStateMachine", 264);
        var info = file.Add("hkbStateMachineStateInfo", 120);
        var clip = file.Add("hkbClipGenerator", 272);
        var triggers = file.Add("hkbClipTriggerArray", 32);
        var transitions = file.Add("hkbStateMachineTransitionInfoArray", 32);
        var effect = file.Add("hkbBlendingTransitionEffect", 144);
        file.Link(file.List(machine + 144, 8, 1), info).Text(info + 96, state).Set(info + 104, 58).Link(info + 88, clip);
        file.Text(clip + 56, "IdleWave").Text(clip + 72, "Animations\\IdleWave.hkx").Link(clip + 80, triggers).Set(clip + 100, BitConverter.SingleToInt32Bits(1));
        var ways = file.List(transitions + 16, 72, 2);
        file.Set(ways + 48, 1, 0, 0, 7).Link(ways + 72 + 32, effect).Set(ways + 72 + 48, 2, 15, 0, 58, 0x29000000);
        return file.Write();
    }

    private ModManager Manager() => new(
        ProfileStore.Open(Path.Combine(_temp, "profiles"), Ini(), Path.Combine(_temp, "plugins")),
        new ModLibrary(Path.Combine(_temp, "mods")),
        new ModDeployer(Path.Combine(_temp, "game"), Path.Combine(_temp, "deployed.json"), Path.Combine(_temp, "replaced")),
        generated: Path.Combine(_temp, "generated"));

    private string Ini()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_temp, "ini")).FullName;
        File.WriteAllText(Path.Combine(folder, "Skyrim.ini"), "");
        File.WriteAllText(Path.Combine(folder, "SkyrimPrefs.ini"), "");
        return folder;
    }

    private Mod Add(ModManager manager, string name, params (string, byte[])[] files)
    {
        using var archive = ModArchive.Open(Zip(_temp, name, files));
        var analysis = ModAnalysis.Of(archive);
        Assert.Null(analysis.Problem);
        var mod = manager.Import(archive, analysis);
        manager.SetEnabled(mod, true);
        return mod;
    }

    private HavokImage Deployed(string file) => new(File.ReadAllBytes(Path.Combine(_data, file)));

    private static List<string?> EventsOf(HavokImage image) => image.Items(image.Objects("hkbBehaviorGraphStringData").Single() + 16, 8).Select(image.Text).ToList();

    [Fact]
    public void Neue_Bewegungen_kommen_nach_dem_Vorbild_ins_Spiel_und_gehen_wieder()
    {
        var manager = Manager();
        var mod = Add(manager, "a.skmod", ("mod.json", Text(Manifest)), ("animations.json", Text($"[{Hello}, {Nod}]")));
        Assert.Equal("Winken", File.ReadAllText(Path.Combine(_data, Folder, "animations/nordcore/demo/Hello.hkx")));

        var image = Deployed(Moves);
        Assert.Equal(["Start", "Stop", "IdleWave", "demo_Hello", "demo_Nod"], EventsOf(image));
        Assert.Equal(5, image.Int(image.Objects("hkbBehaviorGraphData").Single() + 64 + 8));
        var states = image.Items(image.Objects("hkbStateMachine").Single() + 144, 8).Select(item => image.Target(item)!.Value).ToList();
        Assert.Equal(["IdleWave", "demo_Hello", "demo_Nod"], states.Select(state => image.Text(state + 96)));
        var ids = states.Select(state => image.Int(state + 104)).ToList();
        Assert.Equal((58, 3), (ids[0], ids.Distinct().Count()));

        var clips = states.Select(state => image.Target(state + 88)!.Value).ToList();
        Assert.Equal(["Animations\\IdleWave.hkx", "Animations\\nordcore\\demo\\Hello.hkx", "Animations\\nordcore\\demo\\Nod.hkx"], clips.Select(clip => image.Text(clip + 72)));
        // Nur was sich nicht wiederholt, meldet sein Ende.
        Assert.Equal([true, false, true], clips.Select(clip => image.Target(clip + 80) is not null));
        Assert.Equal([0, 1, 0], clips.Select(clip => image.Int(clip + 112) >> 16 & 0xFF));
        Assert.Equal([1f, 0.5f, 1f], clips.Select(clip => BitConverter.Int32BitsToSingle(image.Int(clip + 100))));

        var ways = image.Items(image.Objects("hkbStateMachineTransitionInfoArray").Single() + 16, 72);
        Assert.Equal([(1, 0, 7), (2, 15, 58), (3, 15, ids[1]), (4, 15, ids[2])], ways.Select(way => (image.Int(way + 48), image.Int(way + 52), image.Int(way + 60))));
        Assert.Single(ways.Skip(1).Select(way => (image.Target(way + 32), image.Int(way + 64))).Distinct());

        Assert.Equal(["Start", "IdleWave", "demo_Hello", "demo_Nod"], EventsOf(Deployed(Folder + "behaviors/0_master.hkx")));
        foreach (var file in new[] { "characters/defaultmale.hkx", "characters female/defaultfemale.hkx" })
        {
            var character = Deployed(Folder + file);
            Assert.Equal(["Animations\\IdleWave.hkx", "Animations\\nordcore\\demo\\Hello.hkx", "Animations\\nordcore\\demo\\Nod.hkx"],
                character.Items(character.Objects("hkbCharacterStringData").Single() + 48, 8).Select(character.Text));
        }

        manager.SetEnabled(mod, false);
        Assert.False(File.Exists(Path.Combine(_data, Moves)));
    }

    [Fact]
    public void Verhaltensdateien_anderer_Mods_bleiben_die_Grundlage()
    {
        var manager = Manager();
        Add(manager, "a.skmod", ("mod.json", Text(Manifest)), ("animations.json", Text($"[{Hello}]")));
        Add(manager, "b.skmod", ("mod.json", Text(Manifest.Replace("demo", "zwei"))), ("animations.json", Text($"[{Hello}]")));
        Assert.Equal(["Start", "IdleWave", "demo_Hello", "zwei_Hello"], EventsOf(Deployed(Folder + "behaviors/0_master.hkx")));

        // Ein Archiv zählt nur zusammen mit seinem Plugin, eine einzelne Datei geht jedem Archiv vor.
        var archive = FakeGame.Archive(("meshes\\actors\\character\\behaviors\\0_master.hkx", Events("Patch", "IdleWave")));
        var patch = Add(manager, "patch.zip", ("Patch.esp", Plugin(false)), ("Patch.bsa", archive), ("Ohne.bsa", FakeGame.Archive(("meshes\\actors\\character\\behaviors\\0_master.hkx", Events("Falsch")))));
        Assert.Equal(["Patch", "IdleWave", "demo_Hello", "zwei_Hello"], EventsOf(Deployed(Folder + "behaviors/0_master.hkx")));
        Add(manager, "lose.zip", (Folder + "behaviors/0_master.hkx", Events("Lose", "IdleWave")));
        Assert.Equal(["Lose", "IdleWave", "demo_Hello", "zwei_Hello"], EventsOf(Deployed(Folder + "behaviors/0_master.hkx")));
        manager.SetEnabled(patch, false);
        Assert.Equal("Lose", EventsOf(Deployed(Folder + "behaviors/0_master.hkx"))[0]);
    }

    [Fact]
    public void Unpassende_Verhaltensdatei_wird_erklaert_und_nicht_eingesetzt()
    {
        var manager = Manager();
        Add(manager, "lose.zip", (Moves, Behavior("AndererName")));
        using var archive = ModArchive.Open(Zip(_temp, "a.skmod", ("mod.json", Text(Manifest)), ("animations.json", Text($"[{Hello}]"))));
        var mod = manager.Import(archive, ModAnalysis.Of(archive));
        Assert.Contains("keine eigenen ergänzen", Assert.Throws<InvalidDataException>(() => manager.SetEnabled(mod, true)).Message);
        Assert.False(manager.Mods.Single(entry => entry.Mod.Id == mod.Id).Enabled);
        Assert.Equal(Behavior("AndererName"), File.ReadAllBytes(Path.Combine(_data, Moves)));
    }

    [Fact]
    public void Haltungen_drehen_um_die_Achsen_der_stehenden_Figur()
    {
        var json = Text($$"""[ {{Nod}}, { "id": "Late", "poses": [ { "at": 0, "Head": [90, 0, 0], "RightFingers": [0, 60, 0] }, { "at": 20 } ] } ]""");
        var built = CustomAnimations.Build(json, "demo", _ => null, new GameArchives(_data)).ToDictionary(item => Path.GetFileName(item.Target), item => First(item.Content));
        var (rest, bones) = (Rest(), Bones());
        Assert.All(built["Nod.hkx"].Zip(rest), pair => Close(pair.Second, pair.First));

        var late = built["Late.hkx"];
        var head = Array.IndexOf(bones, "NPC Head [Head]");
        Close(rest[head].Position, late[head].Position);
        // Die Wirbelsäule ist um 90 Grad gedreht. Aus der x-Achse der Figur wird für den Kopf deshalb die y-Achse.
        Close(new Vector3(-1, 0, 0), Vector3.Transform(Vector3.UnitZ, late[head].Rotation));
        Assert.Equal(12, late.Zip(rest).Count(pair => Math.Abs(Quaternion.Dot(pair.First.Rotation, pair.Second.Rotation)) < 0.99f) - 1);

        static BoneTransform[] First(byte[] file) => SplineAnimation.FirstFrame(AnimationIn(file));
    }

    private static HavokObject AnimationIn(byte[] file) => (HavokObject)((object?[])((HavokObject)((HavokObject)((object?[])HavokPackfile.Read(file).Values[0]!)[0]!).Values[2]!).Values[2]!)[0]!;

    private static void Close(BoneTransform expected, BoneTransform actual)
    {
        Close(expected.Position, actual.Position);
        Close(expected.Scale, actual.Scale);
        Assert.InRange(Math.Abs(Quaternion.Dot(expected.Rotation, actual.Rotation)), 0.9999f, 1.0001f);
    }

    private static void Close(Vector3 expected, Vector3 actual) => Assert.InRange(Vector3.Distance(expected, actual), 0, 0.002f);

    [Theory]
    [InlineData(0.5, 16)]
    [InlineData(8.5, 256)]
    [InlineData(30, 256)]
    public void Lange_Bewegungen_passen_in_einen_Block(double seconds, int frames)
    {
        var json = Text($$"""[ { "id": "Long", "poses": [ { "at": 0, "Body": [0, 0, 720], "move": [1, 2, 3] }, { "at": {{seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}} } ] } ]""");
        var file = CustomAnimations.Build(json, "demo", _ => null, new GameArchives(_data)).Single().Content;
        var animation = AnimationIn(file);
        Assert.Equal(frames, BitConverter.ToInt32(SplineAnimation.Get(animation, "numFrames")));
        Assert.Equal((float)seconds, BitConverter.ToSingle(SplineAnimation.Get(animation, "duration")));
        Assert.Equal((float)seconds / (frames - 1), BitConverter.ToSingle(SplineAnimation.Get(animation, "frameDuration")), 5);
        // Nach einer Kurve muss der Leser wieder an der richtigen Stelle stehen.
        var first = SplineAnimation.FirstFrame(animation);
        Close(Rest()[1].Position + new Vector3(1, 2, 3), first[1].Position);
        Close(Rest()[^1], first[^1]);
    }

    [Theory]
    [InlineData("{}", "muss eine Liste sein")]
    [InlineData("""[ { "id": "A1" } ]""", "genau eins davon")]
    [InlineData("""[ { "id": "A1", "like": "IdleWave", "file": "a.hkx" } ]""", "genau eins davon")]
    [InlineData("""[ { "id": "A1", "file": "a.fbx" } ]""", ".hkx-Datei")]
    [InlineData("""[ { "id": "A1", "like": "IdleWave", "lop": true } ]""", "„lop“ gibt es nicht")]
    [InlineData("""[ { "id": "A1", "like": "IdleWave", "speed": 0 } ]""", "zwischen 0,1 und 10")]
    [InlineData("""[ { "id": "A1", "poses": [ { "at": 0 } ] } ]""", "mindestens zwei")]
    [InlineData("""[ { "id": "A1", "poses": [ { "at": 1 }, { "at": 2 } ] } ]""", "beginnt bei „at“: 0")]
    [InlineData("""[ { "id": "A1", "poses": [ { "at": 0 }, { "at": 1, "Kopf": [1, 2, 3] } ] } ]""", "„Kopf“ gibt es nicht")]
    [InlineData("""[ { "id": "A1", "poses": [ { "at": 0 }, { "at": 1, "Head": [1, 2] } ] } ]""", "drei Zahlen")]
    public void Schreibfehler_fallen_schon_vor_dem_Import_auf(string json, string expected)
    {
        using var archive = ModArchive.Open(Zip(_temp, "a.skmod", ("mod.json", Text(Manifest)), ("animations.json", Text(json))));
        Assert.Contains(expected, ModAnalysis.Of(archive).Problem);
    }

    [Theory]
    [InlineData(""" "like": "IdleWav" """, "Ähnlich heißen: idlewave")]
    [InlineData(""" "file": "fehlt.hkx" """, "assets/fehlt.hkx fehlt")]
    [InlineData(""" "file": "kaputt.hkx" """, "keine lesbare Animation")]
    [InlineData(""" "file": "skelett.hkx" """, "keine Bewegung")]
    public void Unpassende_Quellen_werden_erklaert(string source, string expected)
    {
        var json = Text($$"""[ { "id": "Mine", {{source}} } ]""");
        byte[]? Asset(string name) => name == "kaputt.hkx" ? [1, 2, 3] : name == "skelett.hkx" ? Skeleton() : null;
        var error = Assert.Throws<InvalidDataException>(() => CustomAnimations.Build(json, "demo", Asset, new GameArchives(_data)).ToList());
        Assert.StartsWith("animations.json, „Mine“: ", error.Message);
        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public void Eigene_Dateien_gehen_mit_Gebautes_bleibt_draussen()
    {
        var manager = Manager();
        var mod = Add(manager, "a.skmod", ("mod.json", Text(Manifest)), ("assets/own.hkx", Idle()), ("animations.json", Text($$"""[ {{Nod}}, { "id": "Own", "file": "own.hkx" } ]""")));
        Assert.Equal(Idle(), File.ReadAllBytes(Path.Combine(_data, Folder, "animations/nordcore/demo/Own.hkx")));
        var saved = Path.Combine(_temp, "b.skmod");
        manager.CreatePackage(mod, saved);
        using var again = ModArchive.Open(saved);
        Assert.Equal(["animations.json", "assets/own.hkx", "mod.json"], again.Files.Select(file => file.Path).Order());
        Assert.Null(ModAnalysis.Of(again).Problem);
    }

    /// <summary>Prüft Lesen und Schreiben an allen Verhaltensdateien, falls NORDCORE_GAME auf Skyrims Ordner zeigt.</summary>
    [Fact]
    public void Echte_Verhaltensdateien_bleiben_beim_Lesen_und_Schreiben_gleich()
    {
        if (Environment.GetEnvironmentVariable("NORDCORE_GAME") is not { Length: > 0 } folder)
        {
            return;
        }

        var archives = new GameArchives(Path.Combine(folder, "Data"));
        var files = archives.Under(Folder).Where(file => file.EndsWith(".hkx") && file.Contains("/behaviors/")).ToList();
        Assert.True(files.Count > 20);
        Assert.All(files, file => Assert.Equal(archives.Read(file), new HavokImage(archives.Read(file)!).Write()));
        var clips = CustomAnimations.ClipsOf(Text($"[{Hello}, {Nod}]"), "demo").ToList();
        Assert.All(BehaviorPatch.Files, file => Assert.True(BehaviorPatch.Apply(file, archives.Read(file)!, clips).Length > archives.Read(file)!.Length));
    }
}
