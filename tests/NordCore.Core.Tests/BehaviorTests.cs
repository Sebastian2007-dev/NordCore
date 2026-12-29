using System.Text;
using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

/// <summary>Mods für Nemesis und Pandora, Ersatz für Skyrims Bewegungen und Bewegungen zu zweit, alles an einer kleinen nachgebauten Verhaltensdatei.</summary>
public sealed class BehaviorTests : IDisposable
{
    private const string Human = "meshes/actors/character/", Master = Human + "behaviors/0_master.hkx", Male = Human + "characters/defaultmale.hkx";
    private const string Motions = "meshes/animationdatasinglefile.txt", Sets = "meshes/animationsetdatasinglefile.txt";

    // Bei dieser Nummer beginnt hkxcmd in 0_master zu zählen.
    private const int First = 105;

    private static readonly string[] Pairs = ["HugA", "KillMoveH2HSneakNeckBreak"];

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly byte[] _master = MasterFile();

    public BehaviorTests()
    {
        var project = new FakeGame.Havok();
        project.Texts(project.Add("hkbProjectStringData", 120) + 48, "Characters\\DefaultMale.hkx");
        var character = new FakeGame.Havok();
        var texts = character.Add("hkbCharacterStringData", 200);
        character.Texts(texts + 48, "Animations\\Male\\mt_idle.hkx");
        character.Text(texts + 184, "Behaviors\\0_Master.hkx");
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(_temp, "Data")).FullName, "Skyrim - Animations.bsa"), FakeGame.Archive(
            (Human + "defaultmale.hkx", project.Write()), (Male, character.Write()), (Master, _master), (Motions, Text(MotionText)), (Sets, Text(SetText))));
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private const string MotionText = "1\nDefaultMale.txt\n10\n1\n0\n1\nWalk\n1\n1\n0\n0\n0\n\n7\n1\n2\n1\n2 0 90 0\n1\n2 0 0 0 1\n\n";

    private const string SetText = """
        2
        DefaultMaleData\DefaultMale.txt
        DefaultFemaleData\DefaultFemale.txt
        1
        Base.txt
        V3
        1
        WeapEquip
        0
        0
        0
        1
        Base.txt
        V3
        0
        0
        0
        0

        """;

    private static HavokObject New(string type, params (string Name, object? Value)[] values)
    {
        var result = new HavokObject(HavokClasses.All[type]);
        foreach (var (name, value) in values)
        {
            result[name] = value;
        }

        return result;
    }

    private static HavokObject Part(HavokObject owner, string member, params (string Name, object? Value)[] values)
    {
        var result = new HavokObject(owner.Type.Members.Single(item => item.Name == member).Struct!);
        foreach (var (name, value) in values)
        {
            result[name] = value;
        }

        return result;
    }

    private static byte[] Int(int value) => BitConverter.GetBytes(value);

    private static HavokObject Clip(string name, string folder = "") => New("hkbClipGenerator", ("name", Text(name)), ("animationName", Text($"Animations\\{folder}{name}.hkx")), ("playbackSpeed", BitConverter.GetBytes(1f)));

    private static HavokObject State(string name, int id, object generator) => New("hkbStateMachineStateInfo", ("name", Text(name)), ("stateId", Int(id)), ("generator", generator));

    private static HavokObject Machine(string name, params HavokObject[] states) => New("hkbStateMachine", ("name", Text(name)), ("states", states.ToArray<object?>()));

    private static byte[] MasterFile()
    {
        string[] events = ["Start", .. Pairs.SelectMany(name => new[] { "pa_" + name, name })];
        string[] variables = ["Speed", "bIsSynced"];
        var texts = New("hkbBehaviorGraphStringData", ("eventNames", events.Select(object? (name) => Text(name)).ToArray()), ("variableNames", variables.Select(object? (name) => Text(name)).ToArray()));
        var values = New("hkbVariableValueSet");
        values["wordVariableValues"] = variables.Select(object? (_) => Part(values, "wordVariableValues", ("value", Int(0)))).ToArray();
        var data = New("hkbBehaviorGraphData", ("stringData", texts), ("variableInitialValues", values));
        data["eventInfos"] = events.Select(object? (_) => Part(data, "eventInfos", ("flags", Int(0)))).ToArray();
        data["variableInfos"] = variables.Select(object? (_) => Part(data, "variableInfos", ("type", new byte[] { 3 }))).ToArray();

        var together = new[] { "MT_PairedAnimationsBehavior", "KillMove_Behavior" }.Zip(Pairs, (name, pair) =>
        {
            var machine = Machine(name, [.. new[] { "pa_" + pair, pair }.Select((half, index) =>
            {
                var clip = New("BSSynchronizedClipGenerator", ("name", Text(half)), ("pClipGenerator", Clip(half)), ("SyncAnimPrefix", index == 0 ? null : Text("2_")));
                var binding = New("hkbVariableBindingSet");
                binding["bindings"] = new object?[] { Part(binding, "bindings", ("memberPath", Text("isActive")), ("variableIndex", Int(1))) };
                var inner = Machine(half + "_Inner", State(half, 0, clip));
                inner["variableBindingSet"] = binding;
                return State(half, 50 + index, inner);
            })]);
            var ways = New("hkbStateMachineTransitionInfoArray");
            ways["transitions"] = Enumerable.Range(0, 2).Select(object? (index) => Part(ways, "transitions", ("eventId", Int(Array.IndexOf(events, pair) - 1 + index)), ("toStateId", Int(50 + index)))).ToArray();
            machine["wildcardTransitions"] = ways;
            return State(name, name.Length, machine);
        });
        var graph = New("hkbBehaviorGraph", ("name", Text("0_Master.hkb")), ("data", data), ("rootGenerator", Machine("MainRootBehavior", [State("Idle", 0, Clip("mt_idle", "Male\\")), State("Walk", 1, Clip("Walk")), .. together])));
        var root = New("hkRootLevelContainer");
        root["namedVariants"] = new object?[] { Part(root, "namedVariants", ("name", Text("hkbBehaviorGraph")), ("className", Text("hkbBehaviorGraph")), ("variant", graph)) };
        return HavokPackfile.Write(root);
    }

    private string Id(Func<HavokObject, bool> which)
    {
        var (root, all) = HavokPackfile.ReadAll(_master);
        return $"#{First + BehaviorMerge.Numbered(root, all).FindIndex(item => which(item)):D4}";
    }

    private string Named(string type, string name) => Id(item => item.Type.Name == type && Name(item["name"]) == name);

    private string Only(string type) => Id(item => item.Type.Name == type);

    private static string Name(object? value) => value is byte[] text ? Encoding.UTF8.GetString(text) : "";

    private static List<string> Names(object? list) => ((object?[]?)list ?? []).Select(Name).ToList();

    private static List<HavokObject> Items(object? list) => ((object?[]?)list ?? []).Cast<HavokObject>().ToList();

    private static int Number(object? value) => BitConverter.ToInt32((byte[])value!);

    private (Dictionary<string, byte[]> Files, IReadOnlyList<string> Missing) Build(params (string Target, string Content)[] files)
    {
        var input = new Dictionary<string, DeployFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var (target, content) in files)
        {
            var source = Path.Combine(_temp, "mod", target.Replace('$', '_'));
            Directory.CreateDirectory(Path.GetDirectoryName(source)!);
            File.WriteAllText(source, content);
            input.Add(target, new DeployFile(target, target.Split('/')[2], source));
        }

        var builder = new BehaviorBuilder(Path.Combine(_temp, "generated"), Path.Combine(_temp, "Data"));
        var built = builder.Build("p", input, []);
        return (built.ToDictionary(file => file.Target, file => File.ReadAllBytes(file.Source), StringComparer.OrdinalIgnoreCase), builder.Missing!);
    }

    private static List<HavokObject> Objects(byte[] file) => [.. HavokPackfile.ReadAll(file).Objects];

    // So sieht ein Patch von Nemesis aus: neu, dann alt.
    private static string Patch(string id, string type, string body) => $"""
        <hkobject name="{id}" class="{type}" signature="0x0">
        {body}
        </hkobject>
        """;

    private string EventPatch(string code, string name)
    {
        string Lines(IEnumerable<string> names) => string.Join('\n', names.Select(item => $"<hkcstring>{item}</hkcstring>"));
        string[] known = ["Start", .. Pairs.SelectMany(pair => new[] { "pa_" + pair, pair })];
        return Patch(Only("hkbBehaviorGraphStringData"), "hkbBehaviorGraphStringData", $"""
            <hkparam name="eventNames" numelements="{known.Length}">
            {Lines(known)}
            <!-- MOD_CODE ~{code}~ OPEN -->
            <hkcstring>{name}</hkcstring>
            <!-- CLOSE -->
            </hkparam>
            """);
    }

    private static string SpeedPatch(string id, string code, string speed) => Patch(id, "hkbClipGenerator", $"""
        <!-- MOD_CODE ~{code}~ OPEN -->
        <hkparam name="playbackSpeed">{speed}</hkparam>
        <!-- ORIGINAL -->
        <hkparam name="playbackSpeed">1.000000</hkparam>
        <!-- CLOSE -->
        """);

    [Fact]
    public void Mehrere_Nemesis_Mods_aendern_dieselbe_Datei()
    {
        var texts = Only("hkbBehaviorGraphStringData");
        var (idle, walk) = (Named("hkbClipGenerator", "mt_idle"), Named("hkbClipGenerator", "Walk"));
        var states = Named("hkbStateMachine", "MainRootBehavior");
        var known = new[] { "Idle", "Walk", "MT_PairedAnimationsBehavior", "KillMove_Behavior" }.Select(name => Named("hkbStateMachineStateInfo", name));
        var (files, missing) = Build(
            ($"nemesis_engine/mod/aaaa/0_master/{texts}.txt", EventPatch("aaaa", "Dodge")),
            ($"nemesis_engine/mod/aaaa/0_master/{idle}.txt", SpeedPatch(idle, "aaaa", "2.000000")),
            ("nemesis_engine/mod/aaaa/0_master/#aaaa$1.txt", Patch("#aaaa$1", "hkbStateMachineStateInfo", $"""<hkparam name="name">DodgeState</hkparam><hkparam name="stateId">77</hkparam><hkparam name="generator">{walk}</hkparam>""")),
            ($"nemesis_engine/mod/aaaa/0_master/{states}.txt", Patch(states, "hkbStateMachine", $"""
                <!-- MOD_CODE ~aaaa~ OPEN -->
                <hkparam name="returnToPreviousStateEventId">$eventID[Dodge]$</hkparam>
                <!-- ORIGINAL -->
                <hkparam name="returnToPreviousStateEventId">0</hkparam>
                <!-- CLOSE -->
                <hkparam name="states" numelements="4">
                {string.Join(' ', known)}
                <!-- MOD_CODE ~aaaa~ OPEN -->
                #aaaa$1
                <!-- CLOSE -->
                </hkparam>
                """)),
            ($"nemesis_engine/mod/bbbb/0_master/{texts}.txt", EventPatch("bbbb", "Dodge")),
            ($"nemesis_engine/mod/bbbb/0_master/{walk}.txt", SpeedPatch(walk, "bbbb", "3.000000")));
        Assert.Empty(missing);
        var all = Objects(files[Master]);
        Assert.Equal(2f, BitConverter.ToSingle((byte[])all.First(item => Name(item.Type.Name == "hkbClipGenerator" ? item["name"] : null) == "mt_idle")["playbackSpeed"]!));
        Assert.Equal(3f, BitConverter.ToSingle((byte[])all.First(item => Name(item.Type.Name == "hkbClipGenerator" ? item["name"] : null) == "Walk")["playbackSpeed"]!));

        // Beide bringen dasselbe Ereignis mit, es darf nur einmal vorkommen.
        var events = Names(all.Single(item => item.Type.Name == "hkbBehaviorGraphStringData")["eventNames"]);
        Assert.Single(events, "Dodge");
        Assert.Equal(events.Count, Items(all.Single(item => item.Type.Name == "hkbBehaviorGraphData")["eventInfos"]).Count);
        var machine = all.Single(item => item.Type.Name == "hkbStateMachine" && Name(item["name"]) == "MainRootBehavior");
        Assert.Equal(events.IndexOf("Dodge"), Number(machine["returnToPreviousStateEventId"]));
        Assert.Equal(["Idle", "Walk", "MT_PairedAnimationsBehavior", "KillMove_Behavior", "DodgeState"], Items(machine["states"]).Select(state => Name(state["name"])));
    }

    [Fact]
    public void Eine_unpassende_Mod_bleibt_ganz_weg()
    {
        var (idle, walk) = (Named("hkbClipGenerator", "mt_idle"), Named("hkbClipGenerator", "Walk"));
        var (files, missing) = Build(
            ($"nemesis_engine/mod/good/0_master/{walk}.txt", SpeedPatch(walk, "good", "3.000000")),
            ($"nemesis_engine/mod/evil/0_master/{idle}.txt", SpeedPatch(idle, "evil", "2.000000")),
            ("nemesis_engine/mod/evil/0_master/#9999.txt", SpeedPatch("#9999", "evil", "2.000000")));
        Assert.Equal(["evil"], missing);
        var speeds = Objects(files[Master]).Where(item => item.Type.Name == "hkbClipGenerator").ToDictionary(item => Name(item["name"]), item => BitConverter.ToSingle((byte[])item["playbackSpeed"]!));
        Assert.Equal((1f, 3f), (speeds["mt_idle"], speeds["Walk"]));
    }

    [Fact]
    public void Pandora_Mods_ersetzen_und_ergaenzen()
    {
        var walk = Named("hkbClipGenerator", "Walk");
        var (files, missing) = Build(("pandora_engine/mod/pan/patches/0_master.xml", $"""
            <patch>
              <replace path="{walk}/playbackSpeed"><hkparam name="playbackSpeed">4.000000</hkparam></replace>
              <append path="{Only("hkbBehaviorGraphStringData")}/eventNames"><hkcstring>PanEvent</hkcstring></append>
            </patch>
            """), ("pandora_engine/mod/native/native/mod.dll", "x"));
        Assert.Equal(["native"], missing);
        var all = Objects(files[Master]);
        Assert.Equal(4f, BitConverter.ToSingle((byte[])all.Single(item => item.Type.Name == "hkbClipGenerator" && Name(item["name"]) == "Walk")["playbackSpeed"]!));
        Assert.Equal("PanEvent", Names(all.Single(item => item.Type.Name == "hkbBehaviorGraphStringData")["eventNames"])[^1]);
    }

    [Fact]
    public void Strecken_und_Bewegungssaetze_kommen_dazu()
    {
        var (files, missing) = Build(
            ("nemesis_engine/mod/aaaa/animationdatasinglefile/DefaultMale/Dash~aaaa$1.txt", "Dash\naaaa$1\n1\n0\n0\n0\n"),
            ("nemesis_engine/mod/aaaa/animationdatasinglefile/DefaultMale/aaaa$1.txt", "aaaa$1\n1.5\n1\n1.5 0 200 0\n1\n1.5 0 0 0 1\n"),
            ("nemesis_engine/mod/aaaa/animationsetdatasinglefile/DefaultMaleData~DefaultMale/Dash.txt", "V3\n1\nDashStart\n0\n0\n0\n"));
        Assert.Empty(missing);
        var motions = Encoding.UTF8.GetString(files[Motions]).ReplaceLineEndings("\n");
        // Die neue Strecke bekommt die nächste freie Nummer.
        Assert.Contains("\nDash\n2\n1\n0\n0\n0\n\n", motions);
        Assert.Contains("\n2\n1.5\n1\n1.5 0 200 0\n1\n1.5 0 0 0 1\n\n", motions);
        var sets = Encoding.UTF8.GetString(files[Sets]).ReplaceLineEndings("\n");
        Assert.Contains("\n2\nBase.txt\nDash.txt\nV3\n", sets);
        Assert.Contains("\nV3\n1\nDashStart\n0\n0\n0\n", sets);
        // Unverändert gelesen und geschrieben bleibt alles gleich.
        Assert.Equal(MotionText, new MotionData(MotionText).Write().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Ersatz_bekommt_einen_Auswahlpunkt()
    {
        const string folder = Human + "animations/Demo/";
        var (files, missing) = Build(
            (folder + "FNIS_Demo_List.txt", "AAprefix dem\nAAset _mtidle 2\nT dem0_mt_idle.hkx FootLeft 0.5"),
            (folder + "dem0_mt_idle.hkx", "x"),
            (Human + "animations/Twin/FNIS_Twin_List.txt", "AAprefix dem\nAAset _mtidle 1"),
            (Human + "animations/Odd/FNIS_Odd_List.txt", "AAprefix odd\nAAset _unbekannt 1"));
        Assert.Equal(["Odd (Ersatz für Skyrims Bewegungen)", "Twin (Ersatz für Skyrims Bewegungen)"], missing.Order(StringComparer.Ordinal));
        var all = Objects(files[Master]);
        var point = Assert.Single(all, item => item.Type.Name == "hkbManualSelectorGenerator");
        // Den zweiten Ersatz gibt es nicht als Datei, dort bleibt Skyrims Bewegung.
        var moves = Items(point["generators"]);
        Assert.Equal(["Animations\\Male\\mt_idle.hkx", "Animations\\Demo\\dem0_mt_idle.hkx", "Animations\\Male\\mt_idle.hkx"], moves.Select(clip => Name(clip["animationName"])));
        var texts = all.Single(item => item.Type.Name == "hkbBehaviorGraphStringData");
        var binding = Items(((HavokObject)point["variableBindingSet"]!)["bindings"]).Single();
        Assert.Equal(("selectedGeneratorIndex", "FNISaa_mtidle"), (Name(binding["memberPath"]), Names(texts["variableNames"])[Number(binding["variableIndex"])]));
        var trigger = Items(((HavokObject)moves[1]["triggers"]!)["triggers"]).Single();
        Assert.Equal("FootLeft", Names(texts["eventNames"])[Number(((HavokObject)trigger["event"]!)["id"])]);
        Assert.Same(point, Items(all.Single(item => item.Type.Name == "hkbStateMachine" && Name(item["name"]) == "MainRootBehavior")["states"])[0]["generator"]);
        Assert.Contains("Animations\\Demo\\dem0_mt_idle.hkx", Names(MovesOf(files[Male])));

        // Ohne diese Skripte fänden die Mods ihren Ersatz im Spiel nicht.
        foreach (var script in new[] { "scripts/FNIS.pex", "scripts/FNIS_aa.pex" })
        {
            Assert.Equal([0xFA, 0x57, 0xC0, 0xDE], files[script].Take(4));
        }

        Assert.Contains("dem", Encoding.Latin1.GetString(files["scripts/FNIS_aa.pex"]));
    }

    // Die nachgebaute Figurendatei hat keine Wurzel, deshalb hier der einfache Leser.
    private static object?[] MovesOf(byte[] file)
    {
        var image = new HavokImage(file);
        return image.Items(image.Objects("hkbCharacterStringData").Single() + 48, 8).Select(object? (item) => Text(image.Text(item)!)).ToArray();
    }

    [Fact]
    public void Paare_bestehen_aus_zwei_Haelften()
    {
        const string folder = Human + "animations/Duo/";
        var (files, missing) = Build(
            (folder + "FNIS_Duo_List.txt", "pa Hold hold.hkx\nkm -o,D4,TBam/2.5,T2_KillActor/3 Slay slay.hkx Sword/1 Shield/2\nMD 4 0 50 0"),
            (Human + "animations/Late/FNIS_Late_List.txt", "pa Hold other.hkx"));
        Assert.Equal(["Late (Bewegungen zu zweit)"], missing);
        var all = Objects(files[Master]);
        var events = Names(all.Single(item => item.Type.Name == "hkbBehaviorGraphStringData")["eventNames"]);
        HavokObject Machine(string name) => all.Single(item => item.Type.Name == "hkbStateMachine" && Name(item["name"]) == name);
        List<(string, float, bool)> Sent(string half) => Items(((HavokObject)Half(half)["triggers"]!)["triggers"])
            .Select(item => (events[Number(((HavokObject)item["event"]!)["id"])], BitConverter.ToSingle((byte[])item["localTime"]!), ((byte[])item["relativeToEndOfClip"]!)[0] == 1)).ToList();
        HavokObject Sync(string half) => all.Single(item => item.Type.Name == "BSSynchronizedClipGenerator" && Name(item["name"]) == half);
        HavokObject Half(string half) => (HavokObject)Sync(half)["pClipGenerator"]!;

        foreach (var (machine, name) in new[] { ("MT_PairedAnimationsBehavior", "Hold"), ("KillMove_Behavior", "Slay") })
        {
            var states = Items(Machine(machine)["states"]);
            var ways = Items(((HavokObject)Machine(machine)["wildcardTransitions"]!)["transitions"]);
            Assert.Equal((4, 4), (states.Count, ways.Count));
            Assert.Equal(["pa_" + name, name], ways.Skip(2).Select(way => events[Number(way["eventId"])]));
            Assert.Equal(states.Skip(2).Select(state => Number(state["stateId"])), ways.Skip(2).Select(way => Number(way["toStateId"])));
        }

        Assert.Equal([("NPCpairedStop", -0.05f, true), ("NPCPairEnd", -0.05f, true)], Sent("pa_Hold"));
        Assert.Equal([("NPCKillMoveStart", 0, false), ("Bam", 2.5f, false), ("NPCBam", 2.5f, false), ("NPCpairedStop", 4, false), ("NPCKillMoveEnd", 4, false), ("NPCPairEnd", 4, false)], Sent("pa_Slay"));
        // Den Zeitpunkt des Todes nennt die Mod selbst, er kommt nicht noch einmal am Ende.
        Assert.Equal([("2_KillMoveStart", 0, false), ("2_KillActor", 3, false), ("2_KillMoveEnd", 4, false), ("2_PairEnd", 4, false)], Sent("Slay"));
        Assert.Equal(("", "2_"), (Name(Sync("pa_Slay")["SyncAnimPrefix"]), Name(Sync("Slay")["SyncAnimPrefix"])));
        Assert.Equal("Animations\\Duo\\slay.hkx", Name(Half("Slay")["animationName"]));
        string Held(string half) => Name(Items(((HavokObject)all.Single(item => item.Type.Name == "hkbStateMachineStateInfo" && item["generator"] == Sync(half))["enterNotifyEvents"]!)["events"])
            .Select(item => item["payload"]).OfType<HavokObject>().First()["data"]);
        Assert.Equal(("Sword", "Shield"), (Held("pa_Slay"), Held("Slay")));

        // Skyrims eigenes Paar bleibt, wie es war.
        Assert.Null(Half("HugA")["triggers"]);
        Assert.Equal(["Animations\\Male\\mt_idle.hkx", "Animations\\Duo\\hold.hkx", "Animations\\Duo\\slay.hkx"], Names(MovesOf(files[Male])));
        var sets = Encoding.UTF8.GetString(files[Sets]).ReplaceLineEndings("\n");
        var file = $"{MotionSets.Checksum("meshes\\actors\\character\\animations\\duo")}\n{MotionSets.Checksum("slay")}\n7891816";
        // Beide Hälften legen die Strecke zurück, die Drehung bleibt dabei leer.
        var motions = Encoding.UTF8.GetString(files[Motions]).ReplaceLineEndings("\n");
        Assert.All(["\nPaired_Slay\n", "\nNPCPaired_Slay\n"], clip => Assert.Contains(clip, motions));
        Assert.Equal(3, motions.Split("\n4\n1\n4 0 50 0\n1\n4 0 0 0 1\n").Length);
        // Wie bei Skyrims eigenen Paaren hat jedes Ereignis seinen Satz.
        Assert.All(["Slay", "pa_Slay"], trigger => Assert.Equal(3, sets.Split($"V3\n1\n{trigger}\n0\n0\n1\n{file}\n").Length));
    }

    // Der Tisch aus Skyrim im Kleinen: sitzen, Anfang, zufälliger Wechsel, Reden.
    private static byte[] Table()
    {
        string[] events = ["ChairEatingStart", "ChairNextClip", "IdleStop"];
        var texts = New("hkbBehaviorGraphStringData", ("eventNames", events.Select(object? (name) => Text(name)).ToArray()));
        var data = New("hkbBehaviorGraphData", ("stringData", texts));
        data["eventInfos"] = events.Select(object? (_) => Part(data, "eventInfos", ("flags", Int(0)))).ToArray();
        HavokObject Ways(params (int Event, int To)[] ways)
        {
            var list = New("hkbStateMachineTransitionInfoArray");
            list["transitions"] = ways.Select(object? (way) => Part(list, "transitions", ("eventId", Int(way.Event)), ("toStateId", Int(way.To)))).ToArray();
            return list;
        }

        HavokObject Bite(string name)
        {
            var clip = Clip(name);
            clip["triggers"] = New("hkbClipTriggerArray");
            ((HavokObject)clip["triggers"]!)["triggers"] = new object?[] { PairedMoves.Trigger("ChairNextClip", -0.2f, true, new() { ["ChairNextClip"] = 1 }), PairedMoves.Trigger("IdleStop", 1, false, new() { ["IdleStop"] = 2 }) };
            return clip;
        }

        var choice = Machine("ChairEatingIdlesBehavior", State("Base", 0, Bite("Base")), State("Var", 1, Bite("Var")));
        choice["startStateMode"] = new byte[] { 2 };
        choice["wildcardTransitions"] = Ways((1, 0), (1, 1));
        var eating = State("ChairEatingState", 16, Machine("ChairEatingBehavior", State("First", 0, Bite("First")), State("Idles", 1, choice), State("Talk", 2, New("hkbModifierGenerator", ("generator", Bite("Base"))))));
        eating["transitions"] = Ways((2, 65));
        var seated = State("ChairIdleState", 65, Clip("Sit"));
        seated["transitions"] = Ways((0, 16));
        var graph = New("hkbBehaviorGraph", ("name", Text("mt")), ("data", data), ("rootGenerator", Machine("ChairRoot_Behavior", eating, seated)));
        var root = New("hkRootLevelContainer");
        root["namedVariants"] = new object?[] { Part(root, "namedVariants", ("name", Text("hkbBehaviorGraph")), ("className", Text("hkbBehaviorGraph")), ("variant", graph)) };
        return HavokPackfile.Write(root);
    }

    [Fact]
    public void Auf_Stuehlen_wechseln_die_Bewegungen_zufaellig()
    {
        var list = FnisList.Read(Text("ch -o Soup start.hkx Bowl\n+ Soup2 a.hkx\n+ -TSlurp/1.5 Soup3 b.hkx\n+ Soup4 c.hkx\nch Nap nap.hkx"), "Demo");
        CheckChairs(Objects(ChairMoves.Apply(Table(), "Demo", list.Chairs)));
        Assert.Throws<InvalidDataException>(() => ChairMoves.Apply(_master, "Demo", list.Chairs));
    }

    private static void CheckChairs(List<HavokObject> all)
    {
        var events = Names(all.Single(item => item.Type.Name == "hkbBehaviorGraphStringData")["eventNames"]);
        HavokObject Room(string name) => all.Single(item => item.Type.Name == "hkbStateMachineStateInfo" && Name(item["name"]) == name && item["transitions"] is not null);
        string[] Sent(object? list) => Items((list as HavokObject)?["events"]).Select(item => events[Number(item["id"])] + ":" + Name((item["payload"] as HavokObject)?["data"])).ToArray();
        string[] After(HavokObject clip) => Items(((HavokObject)clip["triggers"]!)["triggers"]).Select(item => events[Number(((HavokObject)item["event"]!)["id"])]).ToArray();

        // Vom Sitzen aus geht es hinein, mit „IdleStop“ wieder heraus.
        var (soup, nap) = (Room("Soup"), Room("Nap"));
        var ways = Items(((HavokObject)Room("ChairIdleState")["transitions"]!)["transitions"]);
        Assert.Equal([("Soup", Number(soup["stateId"])), ("Nap", Number(nap["stateId"]))], ways.TakeLast(2).Select(way => (events[Number(way["eventId"])], Number(way["toStateId"]))));
        Assert.Same(Room("ChairEatingState")["transitions"], soup["transitions"]);
        Assert.Equal(["AnimObjLoad:Bowl", "AnimObjDraw:Bowl"], Sent(soup["enterNotifyEvents"]));
        Assert.Equal(["AnimObjectUnequip:"], Sent(soup["exitNotifyEvents"]));
        Assert.Null(nap["enterNotifyEvents"]);

        var parts = Items(((HavokObject)soup["generator"]!)["states"]);
        Assert.Equal([0, 1, 2], parts.Select(state => Number(state["stateId"])));
        Assert.Equal("Animations\\Demo\\start.hkx", Name(((HavokObject)parts[0]["generator"]!)["animationName"]));
        var choice = (HavokObject)parts[1]["generator"]!;
        Assert.Equal(2, ((byte[])choice["startStateMode"]!)[0]);
        var clips = Items(choice["states"]).Select(state => (HavokObject)state["generator"]!).ToList();
        Assert.Equal(["a", "b", "c"], clips.Select(clip => Path.GetFileNameWithoutExtension(Name(clip["animationName"]))));
        Assert.Equal([0, 1, 2], Items(((HavokObject)choice["wildcardTransitions"]!)["transitions"]).Select(way => Number(way["toStateId"])));
        Assert.Equal(["ChairNextClip"], After(clips[0]));
        Assert.Equal(["ChairNextClip", "Slurp"], After(clips[1]));
        Assert.Equal("Animations\\Demo\\a.hkx", Name(((HavokObject)((HavokObject)parts[2]["generator"]!)["generator"]!)["animationName"]));
        // Nur eine Bewegung: Sie wiederholt sich.
        Assert.Equal("Animations\\Demo\\nap.hkx", Name(((HavokObject)Items(((HavokObject)Items(((HavokObject)nap["generator"]!)["states"])[1]["generator"]!)["states"]).Single()["generator"]!)["animationName"]));
    }

    [Fact]
    public void Eine_importierte_Nemesis_Mod_landet_im_Spiel()
    {
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(_temp, "ini")).FullName, "Skyrim.ini"), "[General]\r\n");
        File.WriteAllText(Path.Combine(_temp, "ini", "SkyrimPrefs.ini"), "");
        var manager = new ModManager(
            ProfileStore.Open(Path.Combine(_temp, "profiles"), Path.Combine(_temp, "ini"), Path.Combine(_temp, "plugins")),
            new ModLibrary(Path.Combine(_temp, "mods")),
            new ModDeployer(_temp, Path.Combine(_temp, "deployed.json"), Path.Combine(_temp, "replaced")), generated: Path.Combine(_temp, "generated"));
        var walk = Named("hkbClipGenerator", "Walk");
        using var archive = ModArchive.Open(Zip(_temp, "Schnell.zip", ("Nemesis_Engine/mod/fast/info.ini", Text("name=Schnell")),
            ($"Nemesis_Engine/mod/fast/0_master/{walk}.txt", Text(SpeedPatch(walk, "fast", "5.000000")))));
        var analysis = ModAnalysis.Of(archive);
        Assert.Null(analysis.Problem);
        var mod = manager.Import(archive, analysis);
        Assert.True(mod.HasAnimations);
        manager.SetEnabled(mod, true);
        Assert.Empty(manager.FailedAnimations);
        var deployed = Path.Combine(_temp, "Data", Master);
        Assert.Equal(5f, BitConverter.ToSingle((byte[])Objects(File.ReadAllBytes(deployed)).Single(item => item.Type.Name == "hkbClipGenerator" && Name(item["name"]) == "Walk")["playbackSpeed"]!));
        manager.SetEnabled(mod, false);
        Assert.False(File.Exists(deployed));
    }

    /// <summary>Prüft Zählung und Rückweg an Skyrims echten Dateien, falls NORDCORE_GAME auf den Spielordner zeigt.</summary>
    [Fact]
    public void Echte_Dateien_ueberstehen_Lesen_und_Schreiben()
    {
        if (Environment.GetEnvironmentVariable("NORDCORE_GAME") is not { Length: > 0 } folder)
        {
            return;
        }

        var archives = new GameArchives(Path.Combine(folder, "Data"));
        Assert.All(BehaviorMods.Files.Where(file => file.StartsWith(Human + "behaviors/")).Take(8).Append(Master), file =>
        {
            var content = archives.Read(file)!;
            var (first, second) = (Objects(content), Objects(HavokPackfile.Write(HavokPackfile.Read(content))));
            Assert.Equal(Kinds(first), Kinds(second));
        });

        static IEnumerable<(string, int)> Kinds(List<HavokObject> all) => all.CountBy(item => item.Type.Name).Select(item => (item.Key, item.Value)).Order();

        // Skyrim enthält einige Dateien doppelt, benutzt aber nur eine davon.
        Assert.Equal(216, Names(((HavokObject)Objects(archives.Read(BehaviorMods.Files.Single(file => file.EndsWith("/draugr_skeleton.hkx")))!)
            .Single(item => item.Type.Name == "hkbCharacterStringData"))["animationNames"]).Count);

        // Diese Nummern nennen viele Mods.
        var (root, all) = HavokPackfile.ReadAll(archives.Read(Master)!);
        var order = BehaviorMerge.Numbered(root, all);
        Assert.Equal(("KillMove_Behavior", "MT_PairedAnimationsBehavior"), (Name(order[788 - First]["name"]), Name(order[724 - First]["name"])));

        var chairs = FnisList.Read(Text("ch -o Soup start.hkx Bowl\n+ Soup2 a.hkx\n+ -TSlurp/1.5 Soup3 b.hkx\n+ Soup4 c.hkx\nch Nap nap.hkx"), "Demo").Chairs;
        CheckChairs(Objects(ChairMoves.Apply(archives.Read(Human + "behaviors/mt_behavior.hkx")!, "Demo", chairs)));

        var list = FnisList.Read(Text("pa -D3 Hold hold.hkx\nkm Slay slay.hkx Sword"), "Demo");
        var paired = PairedMoves.Apply(archives.Read(Master)!, list.Pairs);
        Assert.Equal(all.Count(item => item.Type.Name == "BSSynchronizedClipGenerator") + 4, Objects(paired).Count(item => item.Type.Name == "BSSynchronizedClipGenerator"));
    }
}
