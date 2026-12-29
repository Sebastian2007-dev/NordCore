using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class FnisTests : IDisposable
{
    private const string Human = "meshes/actors/character/", Dog = "meshes/actors/canine/";
    private const string Moves = Human + "behaviors/mt_behavior.hkx", Master = Human + "behaviors/0_master.hkx";
    private const string Folder = Human + "animations/Demo/";
    private const string Motions = "meshes/animationdatasinglefile.txt", Sets = "meshes/animationsetdatasinglefile.txt";

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly string _data;

    public FnisTests()
    {
        _data = Directory.CreateDirectory(Path.Combine(_temp, "Data")).FullName;
        File.WriteAllBytes(Path.Combine(_data, "Skyrim - Animations.bsa"), FakeGame.Archive(
            (Human + "defaultmale.hkx", Project("Characters\\DefaultMale.hkx")),
            (Human + "characters/defaultmale.hkx", Character("Behaviors\\0_Master.hkx")),
            (Master, Root()),
            (Moves, Rooms()),
            (Motions, Text("2\nDefaultMale.txt\nDefaultFemale.txt\n3\n1\n0\n1\n0\n3\n1\n0\n1\n0\n")),
            (Sets, Text("2\nDefaultMaleData\\DefaultMale.txt\nDefaultFemaleData\\DefaultFemale.txt\n0\n0\n")),
            // Hund und Wolf teilen sich einen Ordner, haben aber eigene Verhaltensdateien.
            (Dog + "dogproject.hkx", Project("Characters Dog\\Dog.hkx")),
            (Dog + "wolfproject.hkx", Project("Characters Wolf\\Wolf.hkx")),
            (Dog + "characters dog/dog.hkx", Character("Behaviors\\DogBehavior.hkx")),
            (Dog + "characters wolf/wolf.hkx", Character("Behaviors Wolf\\WolfBehavior.hkx")),
            (Dog + "behaviors/dogbehavior.hkx", Root()),
            (Dog + "behaviors wolf/wolfbehavior.hkx", Root())));
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private static byte[] Project(string character)
    {
        var file = new FakeGame.Havok();
        file.Texts(file.Add("hkbProjectStringData", 120) + 48, character);
        return file.Write();
    }

    private static byte[] Character(string behavior)
    {
        var file = new FakeGame.Havok();
        var texts = file.Add("hkbCharacterStringData", 200);
        file.Texts(texts + 48, "Animations\\Idle.hkx");
        file.Text(texts + 184, behavior);
        return file.Write();
    }

    private static int Machine(FakeGame.Havok file, string name, params int[] states)
    {
        var machine = file.Add("hkbStateMachine", 264);
        var list = file.List(machine + 144, 8, states.Length);
        for (var i = 0; i < states.Length; i++)
        {
            file.Link(list + (i * 8), states[i]);
        }

        file.Text(machine + 56, name);
        return machine;
    }

    private static int State(FakeGame.Havok file, string name, int id, int generator)
    {
        var state = file.Add("hkbStateMachineStateInfo", 120);
        file.Text(state + 96, name).Set(state + 104, id).Link(state + 88, generator);
        return state;
    }

    private static int Clip(FakeGame.Havok file, string name)
    {
        var clip = file.Add("hkbClipGenerator", 272);
        file.Text(clip + 56, name).Text(clip + 72, $"Animations\\{name}.hkx");
        return clip;
    }

    private static int Ways(FakeGame.Havok file, int effect, params (int Event, int State, int Nested, int Flags)[] ways)
    {
        var array = file.Add("hkbStateMachineTransitionInfoArray", 32);
        var list = file.List(array + 16, 72, ways.Length);
        for (var i = 0; i < ways.Length; i++)
        {
            var at = list + (i * 72);
            file.Link(at + 32, effect).Set(at + 48, ways[i].Event, ways[i].State, 0, ways[i].Nested, ways[i].Flags << 16);
        }

        return array;
    }

    private static void Names(FakeGame.Havok file, string[] events, string[] variables)
    {
        var texts = file.Add("hkbBehaviorGraphStringData", 80);
        file.Texts(texts + 16, events);
        file.Texts(texts + 48, variables);
        var data = file.Add("hkbBehaviorGraphData", 200);
        file.List(data + 32, 6, variables.Length);
        file.List(data + 64, 4, events.Length);
        var values = file.Add("hkbVariableValueSet", 64);
        file.List(values + 16, 4, variables.Length);
        file.Link(data + 112, values);
    }

    // Außen steht das Sterben, darunter der Automat für alles andere.
    private static byte[] Root()
    {
        var file = new FakeGame.Havok();
        var graph = file.Add("hkbBehaviorGraph", 200);
        var inner = Machine(file, "Demo_RootBehavior", State(file, "Idle", 0, Clip(file, "Idle")));
        file.Link(graph + 128, Machine(file, "Death", State(file, "Alive", 0, inner)));
        Names(file, ["Start"], ["Speed", "bIsSynced"]);
        return file.Write();
    }

    // Die Vorbilder für Möbel und Armhaltungen.
    private static byte[] Rooms()
    {
        var file = new FakeGame.Havok();
        string[] events = ["IdleWallLeanStart", "IdleChairExitStart", "IdleWallLeanEnterInstant", "IdleChairSitting", "OffsetStop", "OffsetBoundStandingStart"];
        Names(file, events, ["Speed"]);
        var effect = file.Add("hkbBlendingTransitionEffect", 144);
        file.Text(effect + 56, "0.5secondBlend");
        file.List(file.Add("hkbStateMachineEventPropertyArray", 32) + 16, 16, 1);
        file.List(file.Add("hkbClipTriggerArray", 32) + 16, 32, 1);
        file.Text(file.Add("hkbStringEventPayload", 32) + 16, "Vorbild");

        var sit = State(file, "Loop", 3, Clip(file, "Lean"));
        file.Link(sit + 80, Ways(file, effect, (1, 4, 0, 0x100)));
        var lean = Machine(file, "WallLeanBehavior", State(file, "Exit", 4, Clip(file, "LeanExit")), sit);
        file.Link(lean + 160, Ways(file, effect, (2, 3, 0, 0xd00))).Set(lean + 104, 3);
        var furniture = Machine(file, "Furniture_BehaviorGraph", State(file, "WallLean_State", 7, lean));
        file.Link(Machine(file, "MT_RootBehavior", State(file, "Furniture", 4, furniture)) + 160, Ways(file, effect, (0, 4, 7, 0x2d00)));
        foreach (var side in new[] { "Right", "Left" })
        {
            var basket = State(file, $"{side}OffsetCarryBasket", 5, Clip(file, "Basket" + side));
            file.Link(basket + 80, Ways(file, effect, (4, 0, 0, 0x100)));
            file.Link(Machine(file, $"Carry{side}ArmBehavior", basket) + 160, Ways(file, effect, (5, 5, 0, 0xd00)));
        }

        return file.Write();
    }

    private static byte[] Attachment(params string[] clips)
    {
        var file = new FakeGame.Havok();
        file.Add("hkbBehaviorGraph", 200);
        foreach (var clip in clips)
        {
            Clip(file, clip);
        }

        return file.Write();
    }

    private (Dictionary<string, HavokImage> Files, IReadOnlyList<string> Missing) Build(params (string Target, byte[] Content)[] files)
    {
        var input = new Dictionary<string, DeployFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var (target, content) in files)
        {
            var source = Path.Combine(_temp, "mod", target);
            Directory.CreateDirectory(Path.GetDirectoryName(source)!);
            File.WriteAllBytes(source, content);
            input.Add(target, new DeployFile(target, "mod", source));
        }

        var builder = new BehaviorBuilder(Path.Combine(_temp, "generated"), _data);
        var built = builder.Build("p", input, []);
        return (built.Where(file => file.Target.EndsWith(".hkx", StringComparison.OrdinalIgnoreCase)).ToDictionary(file => file.Target, file => new HavokImage(File.ReadAllBytes(file.Source)), StringComparer.OrdinalIgnoreCase), builder.Missing!);
    }

    private static int Machine(HavokImage image, string name) => image.Objects("hkbStateMachine").Single(item => image.Text(item + 56) == name);

    private static List<int> States(HavokImage image, int machine) => image.Items(machine + 144, 8).Select(item => image.Target(item)!.Value).ToList();

    private static List<string?> Animations(HavokImage image) => image.Items(image.Objects("hkbCharacterStringData").Single() + 48, 8).Select(image.Text).ToList();

    private static List<string?> Texts(HavokImage image, int at) => image.Items(image.Objects("hkbBehaviorGraphStringData").Single() + at, 8).Select(image.Text).ToList();

    // Ereignisse beim Betreten oder Verlassen, dahinter ihr Text.
    private static string[] Sent(HavokImage image, int at) => image.Target(at) is not { } list ? []
        : image.Items(list + 16, 16).Select(item => Texts(image, 16)[image.Int(item)] + (image.Target(item + 8) is { } text ? ":" + image.Text(text + 16) : "")).ToArray();

    [Fact]
    public void Liste_wird_wie_bei_FNIS_gelesen()
    {
        var list = FnisList.Read(Text("""
            Version V1.0
            ' b Kommentar a.hkx
            b -Tn Simple a.hkx ' dahinter
            s First a.hkx
            + Second b.hkx
            fu -a,B1.5 Enter e.hkx Cup
            + Sit ../Other/s.hkx
            fuo -o Bench b.hkx
            ofa Arm arm.hkx
            pa Pair p.hkx
            AAset idle 3
            AnimVar MyBool BOOL 1
            AnimVar MyInt INT32 7
            AnimVar MyReal REAL 0.5
            AnimVar Broken TEXT x
            b OhneDatei
            """), "Demo");
        Assert.Equal(3, list.Simple.Count);
        Assert.Equal([2, 1], list.Furniture.Select(sequence => sequence.Moves.Count));
        Assert.Equal([false, true], list.Furniture.Select(sequence => sequence.KeepsObjects));
        var (enter, sit) = (list.Furniture[0].Moves[0], list.Furniture[0].Moves[1]);
        Assert.Equal(("Enter", "Animations\\Demo\\e.hkx", 1.5f, true), (enter.Event, enter.File, enter.Blend, enter.Has("a")));
        Assert.Equal(["Cup"], enter.Objects);
        Assert.Equal(("Animations\\Other\\s.hkx", 0.6f), (sit.File, sit.Blend));
        Assert.Equal("Arm", Assert.Single(list.Arms).Event);
        Assert.Equal("Pair", Assert.Single(list.Pairs).Move.Event);
        Assert.Equal(3, list.Alternatives.Sets["idle"]);
        Assert.Equal([("MyBool", 0, 1), ("MyInt", 3, 7), ("MyReal", 4, BitConverter.SingleToInt32Bits(0.5f))], list.Variables.Select(item => (item.Name, (int)item.Type, item.Value)));
    }

    [Fact]
    public void Strecken_gehoeren_zur_Bewegung_davor()
    {
        var list = FnisList.Read(Text("""
            MD 1 1 1 1
            b Walk w.hkx
            MD 1.25 0 60 0
            MD kaputt 0 0 0
            RD 1.25 90
            RD 2 0 0 0 1
            ch Eat eat.hkx
            + Drink drink.hkx
            MD 1 0 0 5
            b Wave wave.hkx
            """), "Demo");
        var walk = list.Moving.First();
        Assert.Equal(["Walk", "Drink"], list.Moving.Select(move => move.Event));
        Assert.Equal(["1.25 0 60 0"], walk.Shifts);
        Assert.Equal(["1.25 0 0 0.707107 0.707107", "2 0 0 0 1"], walk.Turns);
        Assert.Equal(["Walk", "Wave"], list.Simple.Select(move => move.Event));
        Assert.Equal(["Eat", "Drink"], Assert.Single(list.Chairs).Moves.Select(move => move.Event));
    }

    [Fact]
    public void Mitgelieferte_Bewegungen_werden_verknuepft()
    {
        var (files, missing) = Build(
            (Folder + "FNIS_Demo_List.txt", Text("AnimVar MyInt INT32 7\nAnimVar speed REAL 1\nb Wave w.hkx")),
            (Human + "behaviors/FNIS_Demo_Behavior.hkx", Attachment("Demo\\w", "Idle")));
        Assert.Empty(missing);
        Assert.Equal([Human + "characters/defaultmale.hkx", Master], files.Keys.Select(file => file.ToLowerInvariant()).Order(StringComparer.Ordinal).Reverse());
        // Bereits bekannte Bewegungen kommen nicht doppelt hinein.
        Assert.Equal(["Animations\\Idle.hkx", "Animations\\Demo\\w.hkx"], Animations(files[Human + "characters/defaultmale.hkx"]));

        var image = files[Master];
        Assert.Single(States(image, Machine(image, "Death")));
        var states = States(image, Machine(image, "Demo_RootBehavior"));
        Assert.Equal(2, states.Select(state => image.Int(state + 104)).Distinct().Count());
        var link = image.Target(states[1] + 88)!.Value;
        Assert.Equal(link, Assert.Single(image.Objects("hkbBehaviorReferenceGenerator")));
        Assert.Equal("Behaviors\\FNIS_Demo_Behavior.hkx", image.Text(link + 72), ignoreCase: true);
        // Havok kennzeichnet auch leere Listen.
        Assert.Equal((0, int.MinValue), (image.Int(link + 32), image.Int(link + 36)));

        Assert.Equal(["Speed", "bIsSynced", "MyInt"], Texts(image, 48));
        var data = image.Objects("hkbBehaviorGraphData").Single();
        Assert.Equal(3, image.Items(data + 32, 6).Count);
        Assert.Equal([0, 0, 7], image.Items(image.Target(data + 112)!.Value + 16, 4).Select(image.Int));
    }

    [Fact]
    public void Tiere_bekommen_nur_ihre_eigenen_Bewegungen()
    {
        var (files, missing) = Build(
            (Dog + "animations/Demo/FNIS_Demo_wolf_List.txt", Text("b Howl h.hkx")),
            (Dog + "behaviors wolf/FNIS_Demo_wolf_Behavior.hkx", Attachment("Howl")));
        Assert.Empty(missing);
        Assert.Equal([Dog + "behaviors wolf/wolfbehavior.hkx", Dog + "characters wolf/wolf.hkx"], files.Keys.Select(file => file.ToLowerInvariant()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Moebel_laufen_wie_Skyrims_eigene()
    {
        var (files, missing) = Build((Folder + "FNIS_Demo_List.txt", Text("fu -a,o Enter e.hkx Cup\n+ Sit s.hkx\n+ -a Leave l.hkx\nfu Bench b.hkx")));
        Assert.Empty(missing);
        Assert.Equal(5, Animations(files[Human + "characters/defaultmale.hkx"]).Count);
        var image = files[Moves];
        var groups = States(image, Machine(image, "Furniture_BehaviorGraph"));
        Assert.Equal(["WallLean_State", "Enter", "Bench"], groups.Select(state => image.Text(state + 96)));
        Assert.Equal(3, groups.Select(state => image.Int(state + 104)).Distinct().Count());
        Assert.Equal(["HeadTrackingOff"], Sent(image, groups[1] + 64));
        Assert.Equal(["HeadTrackingOn"], Sent(image, groups[1] + 72));

        var own = image.Target(groups[1] + 88)!.Value;
        var states = States(image, own);
        Assert.Equal((0, "Enter,Sit,Leave"), (image.Int(own + 104), string.Join(',', states.Select(state => image.Text(state + 96)))));
        Assert.Equal(["AnimObjLoad:Cup", "AnimObjDraw:Cup"], Sent(image, states[0] + 64));
        Assert.Equal(["AnimObjectUnequip"], Sent(image, states[0] + 72));
        Assert.Equal(["IdleChairSitting"], Sent(image, states[1] + 64));
        Assert.Empty(Sent(image, states[2] + 64));

        // Aus jeder Bewegung führt das Aufstehen zur letzten, einmalige gehen von selbst weiter.
        var names = Texts(image, 16);
        var up = image.Items(image.Target(states[1] + 80)!.Value + 16, 72).Single();
        Assert.Equal(("IdleChairExitStart", 2), (names[image.Int(up + 48)], image.Int(up + 52)));
        Assert.Null(image.Target(states[2] + 80));
        string[] After(int state) => image.Target(image.Target(state + 88)!.Value + 80) is not { } list ? [] : image.Items(list + 16, 32).Select(item => names[image.Int(item + 8)]!).ToArray();
        Assert.Equal(["Sit"], After(states[0]));
        Assert.Empty(After(states[1]));
        Assert.Equal(["Leave_DONE", "IdleFurnitureExit"], After(states[2]));
        Assert.Equal([("Sit", 1), ("Leave", 2)], image.Items(image.Target(own + 160)!.Value + 16, 72).Select(way => (names[image.Int(way + 48)]!, image.Int(way + 52))));

        var ways = image.Items(image.Target(Machine(image, "MT_RootBehavior") + 160)!.Value + 16, 72);
        Assert.Equal([("IdleWallLeanStart", 4, 7), ("Enter", 4, image.Int(groups[1] + 104)), ("Bench", 4, image.Int(groups[2] + 104))],
            ways.Select(way => (names[image.Int(way + 48)]!, image.Int(way + 52), image.Int(way + 60))));
        // Das Vorbild selbst bleibt, wie es war.
        Assert.Equal(["Exit", "Loop"], States(image, Machine(image, "WallLeanBehavior")).Select(state => image.Text(state + 96)));
    }

    [Fact]
    public void Moebel_und_Armhaltungen_senden_eigene_Ausloeser()
    {
        var (files, missing) = Build((Folder + "FNIS_Demo_List.txt", Text("fu -a Enter e.hkx\n+ -a,TBam/1.5 Leave l.hkx\nofa -TClick/0.5 Hold h.hkx\nch Eat eat.hkx")));
        Assert.Equal(["Demo (Bewegungen auf Stühlen)"], missing);
        var image = files[Moves];
        var names = Texts(image, 16);
        (string?, float, int)[] Of(string clip) => image.Items(image.Target(image.Objects("hkbClipGenerator").First(item => image.Text(item + 56) == clip) + 80)!.Value + 16, 32)
            .Select(item => (names[image.Int(item + 8)], BitConverter.Int32BitsToSingle(image.Int(item)), image.Int(item + 24) & 1)).ToArray();
        Assert.Equal(("Bam", 1.5f, 0), Of("Demo_Leave")[0]);
        // Was NordCore selbst ergänzt, zählt vom Ende der Bewegung.
        Assert.All(Of("Demo_Leave")[1..], trigger => Assert.Equal(1, trigger.Item3));
        Assert.Equal([("Click", 0.5f, 0)], Of("Demo_Hold"));
    }

    [Fact]
    public void Skyrim_erfaehrt_welche_Dateien_ein_Moebelstueck_braucht()
    {
        var (_, missing) = Build((Folder + "FNIS_Demo_List.txt", Text("fu -a Enter e.hkx\n+ Sit s.hkx\n+ -a Leave l.hkx\nMD 2 0 60 0\nofa Hold h.hkx")));
        Assert.Empty(missing);
        string Read(string file) => File.ReadAllText(Directory.GetFiles(Path.Combine(_temp, "generated"), Path.GetFileName(file), SearchOption.AllDirectories).Single()).ReplaceLineEndings("\n");
        var folder = MotionSets.Checksum(Folder.TrimEnd('/'));
        string Files(params string[] names) => string.Concat(names.Select(name => $"{folder}\n{MotionSets.Checksum(name)}\n7891816\n"));

        // Ein Satz für das ganze Möbelstück, bei Mann und Frau.
        var sets = Read(Sets);
        Assert.Equal(3, sets.Split($"V3\n3\nEnter\nSit\nLeave\n0\n0\n3\n{Files("e", "s", "l")}").Length);
        Assert.Equal(3, sets.Split($"V3\n1\nHold\n0\n0\n1\n{Files("h")}").Length);
        // Auch wer stehen bleibt, braucht einen Eintrag. Genannte Strecken bleiben erhalten, im nachgebauten Spiel gibt es dafür nur den Mann.
        var motions = Read(Motions);
        Assert.All(["Enter", "Sit", "Leave", "Hold"], name => Assert.Equal(3, motions.Split($"\nDemo_{name}\n").Length));
        Assert.Equal(2, motions.Split("\n2\n1\n2 0 60 0\n1\n2 0 0 0 1\n").Length);
    }

    [Fact]
    public void Armhaltungen_gelten_fuer_beide_Arme()
    {
        var (files, missing) = Build((Folder + "FNIS_Demo_List.txt", Text("ofa -o Hold h.hkx Cup")));
        Assert.Empty(missing);
        var image = files[Moves];
        foreach (var side in new[] { "Right", "Left" })
        {
            var machine = Machine(image, $"Carry{side}ArmBehavior");
            var states = States(image, machine);
            Assert.Equal([$"{side}OffsetCarryBasket", $"{side}_Hold"], states.Select(state => image.Text(state + 96)));
            Assert.Equal(image.Target(states[0] + 80), image.Target(states[1] + 80));
            Assert.Equal(side == "Right" ? 2 : 0, Sent(image, states[1] + 64).Length);
            var way = image.Items(image.Target(machine + 160)!.Value + 16, 72)[1];
            Assert.Equal(("Hold", image.Int(states[1] + 104)), (Texts(image, 16)[image.Int(way + 48)], image.Int(way + 52)));
        }
    }

    [Fact]
    public void Eine_kaputte_Mod_haelt_die_anderen_nicht_auf()
    {
        var broken = Human + "animations/Broken/FNIS_Broken_List.txt";
        var (files, missing) = Build(
            (Folder + "FNIS_Demo_List.txt", Text("b Wave w.hkx\npa Pair p.hkx")),
            (Human + "behaviors/FNIS_Demo_Behavior.hkx", Attachment("w")),
            (broken, Text("b Wave w.hkx")), (Human + "behaviors/FNIS_Broken_Behavior.hkx", [1, 2, 3]),
            (Human + "animations/Lost/FNIS_Lost_List.txt", Text("b Wave w.hkx")),
            (Dog + "animations/Seat/FNIS_Seat_List.txt", Text("fu Seat s.hkx")));
        Assert.Equal(["Broken", "Demo (Bewegungen zu zweit)", "Lost", "Seat (Möbel und Armhaltungen)"], missing.Order(StringComparer.Ordinal));
        Assert.Equal("behaviors\\FNIS_Demo_Behavior.hkx", files[Master].Text(files[Master].Objects("hkbBehaviorReferenceGenerator").Single() + 72), ignoreCase: true);
    }

    /// <summary>Baut Möbel, Armhaltungen und Verknüpfungen in Skyrims echte Dateien, falls NORDCORE_GAME auf den Spielordner zeigt.</summary>
    [Fact]
    public void Echte_Verhaltensdateien_nehmen_alles_auf()
    {
        if (Environment.GetEnvironmentVariable("NORDCORE_GAME") is not { Length: > 0 } folder)
        {
            return;
        }

        var archives = new GameArchives(Path.Combine(folder, "Data"));
        var list = FnisList.Read(Text("fu -a,o Enter e.hkx Cup\n+ Sit s.hkx\n+ -a Leave l.hkx\nofa Hold h.hkx\nAnimVar MyInt INT32 7"), "Demo");
        var moves = new HavokImage(archives.Read(Moves)!);
        FnisPatch.AddFurniture(moves, "Demo", list.Furniture);
        FnisPatch.AddArms(moves, "Demo", list.Arms);
        Assert.NotEmpty(new HavokImage(moves.Write()).Objects("hkbStateMachine"));
        // Falmer kennen die Klasse für Verknüpfungen noch nicht.
        foreach (var file in new[] { Master, "meshes/actors/falmer/behaviors/falmerbehavior.hkx" })
        {
            var image = new HavokImage(archives.Read(file)!);
            var before = image.Objects("hkbBehaviorReferenceGenerator").Count();
            FnisPatch.Link(image, ["Behaviors\\FNIS_Demo_Behavior.hkx"]);
            FnisPatch.AddVariables(image, list.Variables);
            Assert.Equal(before + 1, new HavokImage(image.Write()).Objects("hkbBehaviorReferenceGenerator").Count());
        }
    }
}
