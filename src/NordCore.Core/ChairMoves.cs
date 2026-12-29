using static NordCore.Core.PairedMoves;

namespace NordCore.Core;

/// <summary>
/// Trägt Bewegungen auf Stühlen ein. Vorbild ist das Essen am Tisch aus Skyrim: Die erste Bewegung läuft einmal, danach wechselt Skyrim zufällig
/// zwischen den übrigen, bis die Figur aufhört. Spricht sie jemand an, sitzt sie mit der zweiten Bewegung weiter.
/// </summary>
internal static class ChairMoves
{
    private const string Start = "ChairEatingStart", Seated = "ChairIdleState", Model = "ChairEatingState";

    /// <exception cref="InvalidDataException">Die Datei ist beschädigt oder zu stark verändert.</exception>
    public static byte[] Apply(byte[] content, string mod, IReadOnlyList<FnisSequence> sequences)
    {
        var image = new HavokImage(content);
        BehaviorPatch.AddEvents(image, sequences.SelectMany(sequence => sequence.Moves).SelectMany(move => move.Triggers.Select(trigger => trigger.Event).Prepend(move.Event)).Concat([Load, Draw, Unequip]));
        var (root, objects) = HavokPackfile.ReadAll(image.Write());
        var events = EventsIn(objects);
        var room = Only(objects.Where(item => item.Type.Name == "hkbStateMachine" && List(item, "states").OfType<HavokObject>().Any(state => Text(state["name"]) == Model)));
        var states = List(room, "states").OfType<HavokObject>().ToList();
        var model = Only(states.Where(state => Text(state["name"]) == Model));
        var ways = Only(states.Where(state => Text(state["name"]) == Seated))["transitions"] as HavokObject ?? throw BehaviorPatch.Unknown();
        var transitions = List(ways, "transitions").OfType<HavokObject>().ToList();
        var way = Only(transitions.Where(item => Number(item["eventId"]) == events.GetValueOrDefault(Start, -1)));
        var used = states.Select(state => Number(state["stateId"])).ToHashSet();
        foreach (var moves in sequences.Select(sequence => sequence.Moves))
        {
            var id = BehaviorPatch.NewId(used, moves[0].Event);
            var state = Shallow(model);
            state["name"] = PatchText.Bytes(moves[0].Event);
            state["stateId"] = BitConverter.GetBytes(id);
            state["generator"] = Machine(model["generator"] as HavokObject ?? throw BehaviorPatch.Unknown(), mod, moves, events);
            var held = moves.SelectMany(move => move.Objects).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            state["enterNotifyEvents"] = Notify([.. held.SelectMany(item => ((string, string?)[])[(Load, item), (Draw, item)])], events);
            state["exitNotifyEvents"] = Notify(held.Count > 0 ? [(Unequip, null)] : [], events);
            states.Add(state);
            var start = Shallow(way);
            start["eventId"] = BitConverter.GetBytes(events[moves[0].Event]);
            start["toStateId"] = BitConverter.GetBytes(id);
            transitions.Add(start);
        }

        room["states"] = states.ToArray<object?>();
        ways["transitions"] = transitions.ToArray<object?>();
        return HavokPackfile.Write(root);
    }

    // Die drei Zustände des Vorbilds: Anfang, zufälliger Wechsel und Reden.
    private static HavokObject Machine(HavokObject source, string mod, List<FnisMove> moves, Dictionary<string, int> events)
    {
        if (List(source, "states") is not [HavokObject first, HavokObject idles, HavokObject talk] || idles["generator"] is not HavokObject choice
            || choice["wildcardTransitions"] is not HavokObject ways || List(ways, "transitions") is not [HavokObject jump, ..]
            || List(choice, "states").OfType<HavokObject>().ToList() is not { Count: > 0 } models)
        {
            throw BehaviorPatch.Unknown();
        }

        // Nennt die Liste nur eine Bewegung, ist sie Anfang und Wiederholung zugleich.
        var rest = moves.Count > 1 ? moves[1..] : moves;
        var name = $"{mod}_{moves[0].Event}";
        var next = Named(choice, name + "_Idles");
        next["states"] = rest.Select(object? (move, index) =>
        {
            var state = With(models[Math.Min(index, models.Count - 1)], move.Event, item => Clip(item, FnisPatch.NameOf(mod, move), move, events));
            state["stateId"] = BitConverter.GetBytes(index);
            return state;
        }).ToArray();
        next["wildcardTransitions"] = Shallow(ways);
        ((HavokObject)next["wildcardTransitions"]!)["transitions"] = rest.Select(object? (_, index) =>
        {
            var way = Shallow(jump);
            way["toStateId"] = BitConverter.GetBytes(index);
            return way;
        }).ToArray();

        var machine = Named(source, name + "_Behavior");
        machine["states"] = new object?[]
        {
            With(first, name + "_Start", item => Clip(item, FnisPatch.NameOf(mod, moves[0]), moves[0], events)),
            With(idles, name + "_Next", _ => next),
            With(talk, name + "_Talk", item =>
            {
                var modifier = Shallow(item);
                modifier["generator"] = Clip(item["generator"] as HavokObject, name + "_Talking", rest[0], events);
                return modifier;
            }),
        };
        return machine;
    }

    private static HavokObject With(HavokObject source, string name, Func<HavokObject, HavokObject> generator)
    {
        var state = Named(source, name);
        state["generator"] = generator(source["generator"] as HavokObject ?? throw BehaviorPatch.Unknown());
        return state;
    }

    // Vom Vorbild bleibt nur der Auslöser am Ende, der zur nächsten Bewegung führt. Alle anderen passen zu Skyrims eigener Datei.
    private static HavokObject Clip(HavokObject? source, string name, FnisMove move, Dictionary<string, int> events)
    {
        if (source?.Type.Name != "hkbClipGenerator" || source["triggers"] is not HavokObject triggers)
        {
            throw BehaviorPatch.Unknown();
        }

        var clip = Named(source, name);
        clip["animationName"] = PatchText.Bytes(move.File);
        var list = Shallow(triggers);
        list["triggers"] = (object?[])[.. List(triggers, "triggers").OfType<HavokObject>().Where(item => item["relativeToEndOfClip"] is byte[] and [1]),
            .. move.Triggers.Select(trigger => Trigger(trigger.Event, trigger.Time, false, events))];
        clip["triggers"] = list;
        return clip;
    }

    private static HavokObject Named(HavokObject source, string name)
    {
        var copy = Shallow(source);
        copy["name"] = PatchText.Bytes(name);
        return copy;
    }

    private static HavokObject Only(IEnumerable<HavokObject> items) => items.ToList() is [var only] ? only : throw BehaviorPatch.Unknown();
}
