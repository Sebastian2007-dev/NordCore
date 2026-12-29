using System.Text;

namespace NordCore.Core;

/// <summary>
/// Trägt Bewegungen zu zweit und Todesstöße ein. Jede besteht aus zwei Hälften, die Skyrim gleichzeitig abspielt: Wer sie beginnt, folgt dem Ereignis
/// mit „pa_“ davor, das Gegenüber dem ohne. Vorbild sind zwei Paare aus Skyrim, die denselben Aufbau haben.
/// </summary>
internal static class PairedMoves
{
    private const string Lead = "pa_", LookOff = "HeadTrackingOff", LookOn = "HeadTrackingOn", Load = "AnimObjLoad", Draw = "AnimObjDraw", Unequip = "AnimObjectUnequip";

    // Ohne genannte Dauer kurz vor Schluss, damit das Ereignis sicher noch in die Bewegung fällt.
    private const float BeforeEnd = -0.05f;

    /// <param name="Machine">Der Automat, in dem Skyrims eigene Paare dieser Art stehen.</param>
    /// <param name="Event">Das Paar, das als Vorbild dient.</param>
    private sealed record Kind(string Machine, string Event, string[] LeadStart, string[] LeadEnd, string[] OtherStart, string[] OtherEnd);

    private static readonly Kind Pair = new("MT_PairedAnimationsBehavior", "HugA", [], ["NPCpairedStop", "NPCPairEnd"], [], ["2_pairedStop"]);

    private static readonly Kind Kill = new("KillMove_Behavior", "KillMoveH2HSneakNeckBreak",
        ["NPCKillMoveStart"], ["NPCpairedStop", "NPCKillMoveEnd", "NPCPairEnd"], ["2_KillMoveStart"], ["2_KillMoveEnd", "2_KillActor", "2_PairEnd"]);

    /// <summary>Die beiden Ereignisse eines Paars.</summary>
    public static string[] EventsOf(FnisPair pair) => [pair.Move.Event, Lead + pair.Move.Event];

    /// <summary>So heißen die beiden Clips.</summary>
    public static string[] ClipsOf(FnisPair pair) => [NameOf(pair, true), NameOf(pair, false)];

    private static string NameOf(FnisPair pair, bool isLead) => $"{(isLead ? "" : "NPC")}Paired_{pair.Move.Event}";

    /// <exception cref="InvalidDataException">Die Datei ist beschädigt oder zu stark verändert.</exception>
    public static byte[] Apply(byte[] content, IReadOnlyList<FnisPair> pairs)
    {
        var image = new HavokImage(content);
        BehaviorPatch.AddEvents(image, pairs.SelectMany(pair => EventsOf(pair).Concat(pair.Lead.Concat(pair.Other).Select(trigger => trigger.Event)))
            .Concat(new[] { Pair, Kill }.SelectMany(kind => (string[])[.. kind.LeadStart, .. kind.LeadEnd, .. kind.OtherStart, .. kind.OtherEnd]))
            .Concat([LookOff, LookOn, Load, Draw, Unequip]));
        var (root, objects) = HavokPackfile.ReadAll(image.Write());
        var events = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (index, name) in List(objects.Single(item => item.Type.Name == "hkbBehaviorGraphStringData"), "eventNames").Index())
        {
            events.TryAdd(Text(name), index);
        }

        foreach (var group in pairs.GroupBy(pair => pair.IsKill ? Kill : Pair))
        {
            var kind = group.Key;
            var machine = objects.Where(item => item.Type.Name == "hkbStateMachine" && Text(item["name"]) == kind.Machine).ToList() is [var only] ? only : throw BehaviorPatch.Unknown();
            var ways = machine["wildcardTransitions"] as HavokObject ?? throw BehaviorPatch.Unknown();
            var states = List(machine, "states").OfType<HavokObject>().ToList();
            var transitions = List(ways, "transitions").OfType<HavokObject>().ToList();
            var used = states.Select(state => Number(state["stateId"])).ToHashSet();
            var models = new[] { Lead + kind.Event, kind.Event }.Select(name =>
            {
                var way = transitions.Find(item => Number(item["eventId"]) == events.GetValueOrDefault(name, -1)) ?? throw BehaviorPatch.Unknown();
                return (Way: way, State: states.Find(state => Number(state["stateId"]) == Number(way["toStateId"])) ?? throw BehaviorPatch.Unknown());
            }).ToArray();
            foreach (var pair in group)
            {
                foreach (var (model, isLead) in new[] { (models[0], true), (models[1], false) })
                {
                    var name = (isLead ? Lead : "") + pair.Move.Event;
                    var id = BehaviorPatch.NewId(used, name);
                    var state = Copy(model.State, pair, isLead, name, kind, events);
                    state["stateId"] = BitConverter.GetBytes(id);
                    states.Add(state);
                    var way = Shallow(model.Way);
                    way["eventId"] = BitConverter.GetBytes(events[name]);
                    way["toStateId"] = BitConverter.GetBytes(id);
                    transitions.Add(way);
                }
            }

            machine["states"] = states.ToArray<object?>();
            ways["transitions"] = transitions.ToArray<object?>();
        }

        return HavokPackfile.Write(root);
    }

    // Kopiert die Kette vom Zustand bis zur Bewegung. Alles andere, etwa der Schalter für die Kamera, bleibt gemeinsam.
    private static HavokObject Copy(HavokObject source, FnisPair pair, bool isLead, string name, Kind kind, Dictionary<string, int> events)
    {
        var copy = Shallow(source);
        if (source.Type.Name != "hkbVariableBindingSet")
        {
            copy["name"] = PatchText.Bytes($"NordCore_{name}");
        }

        switch (source.Type.Name)
        {
            case "hkbStateMachineStateInfo":
                copy["enterNotifyEvents"] = copy["exitNotifyEvents"] = null;
                copy["generator"] = Next("generator");
                if (((HavokObject)copy["generator"]!).Type.Name == "BSSynchronizedClipGenerator")
                {
                    var objects = pair.Objects(isLead);
                    copy["enterNotifyEvents"] = Notify([.. pair.Move.Has("h") ? (IEnumerable<(string, string?)>)[] : [(LookOff, null)], .. objects.SelectMany(item => ((string, string?)[])[(Load, item), (Draw, item)])], events);
                    copy["exitNotifyEvents"] = Notify([.. pair.Move.Has("h") ? (IEnumerable<(string, string?)>)[] : [(LookOn, null)], .. objects.Count > 0 ? (IEnumerable<(string, string?)>)[(Unequip, null)] : []], events);
                }

                break;
            case "hkbStateMachine":
                copy["variableBindingSet"] = source["variableBindingSet"] is HavokObject ? Next("variableBindingSet") : null;
                copy["states"] = List(source, "states") is [HavokObject only] ? new object?[] { Copy(only, pair, isLead, name, kind, events) } : throw BehaviorPatch.Unknown();
                break;
            case "hkbModifierGenerator":
                copy["generator"] = Next("generator");
                break;
            case "BSSynchronizedClipGenerator":
                copy["name"] = PatchText.Bytes(name);
                copy["pClipGenerator"] = Next("pClipGenerator");
                break;
            case "hkbClipGenerator":
                copy["name"] = PatchText.Bytes(NameOf(pair, isLead));
                copy["animationName"] = PatchText.Bytes(pair.Move.File);
                copy["triggers"] = Triggers(pair, isLead, kind, events);
                break;
            case "hkbVariableBindingSet":
                break;
            default:
                throw BehaviorPatch.Unknown();
        }

        return copy;

        HavokObject Next(string member) => Copy(source[member] as HavokObject ?? throw BehaviorPatch.Unknown(), pair, isLead, name, kind, events);
    }

    private static HavokObject Triggers(FnisPair pair, bool isLead, Kind kind, Dictionary<string, int> events)
    {
        var own = (isLead ? pair.Lead : pair.Other).OrderBy(trigger => trigger.Time).ToList();
        var (start, end) = isLead ? (kind.LeadStart, kind.LeadEnd) : (kind.OtherStart, kind.OtherEnd);
        // Nennt die Mod selbst einen Zeitpunkt, etwa für den Tod, gilt nur der.
        bool IsFree(string name) => !own.Exists(trigger => trigger.Event.Equals(name, StringComparison.OrdinalIgnoreCase));
        var list = new HavokObject(HavokClasses.All["hkbClipTriggerArray"]);
        var type = list.Type.Members.Single(member => member.Name == "triggers").Struct!;
        list["triggers"] = (object?[])[
            .. start.Where(IsFree).Select(name => One(name, 0, false)),
            .. own.Select(trigger => One(trigger.Event, trigger.Time, false)),
            .. end.Where(IsFree).Select(name => One(name, pair.Duration ?? BeforeEnd, pair.Duration is null))];
        return list;

        HavokObject One(string name, float time, bool isFromEnd) => new(type)
        {
            ["localTime"] = BitConverter.GetBytes(time),
            ["event"] = new HavokObject(type.Members.Single(member => member.Name == "event").Struct!) { ["id"] = BitConverter.GetBytes(events[name]) },
            ["relativeToEndOfClip"] = new[] { isFromEnd ? (byte)1 : (byte)0 },
        };
    }

    private static HavokObject? Notify(IReadOnlyList<(string Event, string? Text)> entries, Dictionary<string, int> events)
    {
        if (entries.Count == 0)
        {
            return null;
        }

        var list = new HavokObject(HavokClasses.All["hkbStateMachineEventPropertyArray"]);
        var type = list.Type.Members.Single(member => member.Name == "events").Struct!;
        list["events"] = entries.Select(object? (entry) => new HavokObject(type)
        {
            ["id"] = BitConverter.GetBytes(events[entry.Event]),
            ["payload"] = entry.Text is { } text ? new HavokObject(HavokClasses.All["hkbStringEventPayload"]) { ["data"] = PatchText.Bytes(text) } : null,
        }).ToArray();
        return list;
    }

    private static HavokObject Shallow(HavokObject source)
    {
        var copy = new HavokObject(source.Type);
        source.Values.CopyTo(copy.Values, 0);
        return copy;
    }

    private static object?[] List(HavokObject item, string member) => item[member] as object?[] ?? [];

    private static string Text(object? value) => value is byte[] text ? Encoding.UTF8.GetString(text) : "";

    private static int Number(object? value) => value is byte[] { Length: 4 } bytes ? BitConverter.ToInt32(bytes) : -1;
}
