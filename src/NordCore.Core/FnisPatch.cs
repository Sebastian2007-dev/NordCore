using static NordCore.Core.BehaviorPatch;

namespace NordCore.Core;

/// <summary>
/// Trägt die Bewegungen aus FNIS-Mods in Skyrims Verhaltensdateien ein. Möbel und Armhaltungen entstehen nach dem Vorbild von Skyrims eigenen,
/// alles andere bringt die Mod in einer eigenen Verhaltensdatei mit, die nur verknüpft werden muss.
/// </summary>
internal static class FnisPatch
{
    // So liegen die Angaben in den Objekten der Special Edition.
    private const int MachineSize = 264, ArraySize = 32, EffectSize = 144, ReferenceObjectSize = 88, PayloadSize = 32;
    private const int Binding = 16, CachedBindings = 24, NodeName = 56, GraphRoot = 128;
    private const int MachineStart = 104, MachineWildcards = 160;
    private const int StateListeners = 48, StateEnter = 64, StateExit = 72, StateTransitions = 80, StateChance = 108, StateEnabled = 112;
    private const int ReferenceFile = 72;
    private const int NotifySize = 16, NotifyPayload = 8, PayloadText = 16;
    private const int TriggerSize = 32, TriggerEvent = 8, TriggerFromEnd = 24;
    private const int TransitionEffect = 32, TransitionNested = 60, TransitionTarget = 52;
    private const int EffectDuration = 80;
    private const int VariableNames = 48, VariableInfos = 32, VariableInfoSize = 6, VariableValues = 112;
    private const uint ReferenceSignature = 0x0FCB_5423;

    private const string Lean = "WallLean_State", Sitting = "IdleChairSitting", StandUp = "IdleChairExitStart", Left = "IdleFurnitureExit";
    private const string LookOn = "HeadTrackingOn", LookOff = "HeadTrackingOff", Load = "AnimObjLoad", Draw = "AnimObjDraw", Unequip = "AnimObjectUnequip";

    /// <summary>Bindet mitgelieferte Verhaltensdateien ein.</summary>
    /// <param name="files">Vom Ordner der Figur aus gesehen, etwa „Behaviors\FNIS_Mod_Behavior.hkx“.</param>
    public static void Link(HavokImage image, IReadOnlyList<string> files)
    {
        var machine = Main(image);
        var used = Ids(image, machine);
        var model = image.Target(image.Items(machine + MachineStates, ReferenceSize) is [var first, ..] ? first : throw Unknown()) ?? throw Unknown();
        foreach (var (place, file) in image.Extend(machine + MachineStates, ReferenceSize, files.Count).Zip(files))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var link = image.Create("hkbBehaviorReferenceGenerator", ReferenceSignature, ReferenceObjectSize);
            image.Clear(link + CachedBindings);
            image.SetText(link + NodeName, name);
            image.SetText(link + ReferenceFile, file);
            image.SetTarget(place, State(image, model, name, NewId(used, name), link));
        }
    }

    // Unter der Wurzel liegt oft noch ein Automat, der alles außer dem Sterben steuert. Dort bleibt das Sterben unberührt.
    private static int Main(HavokImage image)
    {
        var root = image.Target(Single(image, "hkbBehaviorGraph") + GraphRoot) ?? throw Unknown();
        var machines = image.Objects("hkbStateMachine").ToHashSet();
        if (!machines.Contains(root))
        {
            throw Unknown();
        }

        var links = image.Links();
        var seen = new HashSet<int> { root };
        var open = new Queue<int>(links[root]);
        while (open.TryDequeue(out var item))
        {
            if (!seen.Add(item))
            {
                continue;
            }

            if (!machines.Contains(item))
            {
                foreach (var next in links[item])
                {
                    open.Enqueue(next);
                }
            }
            else if (image.Text(item + NodeName)?.Contains("RootBehavior", StringComparison.OrdinalIgnoreCase) == true)
            {
                return item;
            }
        }

        return root;
    }

    /// <summary>Ergänzt Möbel. Betreten, Sitzen und Aufstehen laufen wie beim Anlehnen an eine Wand.</summary>
    public static void AddFurniture(HavokImage image, string mod, IReadOnlyList<FnisSequence> sequences)
    {
        var furniture = Named(image, "Furniture_BehaviorGraph");
        var model = States(image, furniture).Called(Lean, image);
        var machine = image.Target(model + StateGenerator) ?? throw Unknown();
        var events = Events(image, sequences.SelectMany(sequence => sequence.Moves.SelectMany(move => move.Triggers.Select(trigger => trigger.Event).Prepend(move.Event))
            .Append(Done(sequence))).Concat([Sitting, StandUp, Left, LookOn, LookOff, Load, Draw, Unequip]));
        var way = Transitions(image).Where(item => image.Int(item.Item + TransitionNested) == image.Int(model + StateId)
            && image.Int(item.Item + TransitionEvent) == EventOf(image, "IdleWallLeanStart")).ToList() is [var one] ? one : throw Unknown();
        var leave = States(image, machine).Where(state => image.Target(state + StateTransitions) is not null)
            .SelectMany(state => image.Items(image.Target(state + StateTransitions)!.Value + FirstArray, TransitionSize)).Where(item => image.Int(item + TransitionEvent) == events[StandUp]).ToList() is [var stand] ? stand : throw Unknown();
        var jump = image.Items((image.Target(machine + MachineWildcards) ?? throw Unknown()) + FirstArray, TransitionSize) is [var wild, ..] ? wild : throw Unknown();
        var clip = States(image, machine).Select(state => image.Target(state + StateGenerator)).OfType<int>().FirstOrDefault(image.Objects("hkbClipGenerator").Contains, -1) is >= 0 and var found ? found : throw Unknown();

        var used = Ids(image, furniture);
        var maker = new Maker(image, events);
        var groups = image.Extend(furniture + MachineStates, ReferenceSize, sequences.Count);
        var ways = image.Extend(way.Array + FirstArray, TransitionSize, sequences.Count);
        var start = image.Items(way.Array + FirstArray, TransitionSize)[way.Index];
        foreach (var (index, sequence) in sequences.Index())
        {
            var (moves, last) = (sequence.Moves, sequence.Moves.Count - 1);
            var own = image.Clone(machine, MachineSize);
            image.SetText(own + NodeName, $"{mod}_{moves[0].Event}_Behavior");
            image.Set(own + MachineStart, 0);
            image.Clear(own + MachineStates);
            var states = image.Extend(own + MachineStates, ReferenceSize, moves.Count);

            // Jede Bewegung nach der ersten lässt sich auch einzeln anstoßen, viele Skripte tun das.
            var jumps = maker.NewList("hkbStateMachineTransitionInfoArray");
            foreach (var (item, move) in image.Extend(jumps + FirstArray, TransitionSize, last).Zip(moves.Skip(1)))
            {
                image.CopyItem(jump, item, TransitionSize);
                image.Set(item + TransitionEvent, events[move.Event]);
                image.Set(item + TransitionTarget, moves.IndexOf(move));
                image.SetTarget(item + TransitionEffect, maker.Effect(move.Blend));
            }

            image.SetTarget(own + MachineWildcards, last > 0 ? jumps : null);
            var standing = maker.NewList("hkbStateMachineTransitionInfoArray");
            var item1 = image.Extend(standing + FirstArray, TransitionSize, 1)[0];
            image.CopyItem(leave, item1, TransitionSize);
            image.Set(item1 + TransitionTarget, last);

            foreach (var (number, move) in moves.Index())
            {
                List<(float, string)> triggers = [];
                if (move.Has("a"))
                {
                    if (number < last)
                    {
                        triggers.Add((-0.3f, moves[number + 1].Event));
                    }
                    else if (!move.Has("Tn"))
                    {
                        triggers.AddRange([(-0.2f, Done(sequence)), (-0.2f, Left)]);
                    }
                }

                var state = State(image, model, move.Event, number, maker.Clip(clip, mod, move, triggers));
                image.SetTarget(state + StateTransitions, number < last ? standing : null);
                List<(string, string?)> enter = (number > 0 && number < last) || (number == 0 && last < 2) ? [(Sitting, null)] : [];
                var holds = !sequence.KeepsObjects && move.Has("o");
                image.SetTarget(state + StateEnter, maker.Notify([.. enter, .. holds ? Objects(move.Objects) : []]));
                image.SetTarget(state + StateExit, maker.Notify(holds && move.Objects.Count > 0 && !move.Has("st") ? [(Unequip, null)] : []));
                image.SetTarget(states[number], state);
            }

            var id = NewId(used, moves[0].Event);
            var group = State(image, model, moves[0].Event, id, own);
            var kept = sequence.KeepsObjects ? moves.SelectMany(move => move.Objects).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : [];
            image.SetTarget(group + StateEnter, maker.Notify([.. moves[0].Has("h") ? (IEnumerable<(string, string?)>)[] : [(LookOff, null)], .. Objects(kept)]));
            image.SetTarget(group + StateExit, maker.Notify([(LookOn, null), .. kept.Count > 0 && !moves[last].Has("st") ? (IEnumerable<(string, string?)>)[(Unequip, null)] : []]));
            image.SetTarget(groups[index], group);
            image.CopyItem(start, ways[index], TransitionSize);
            image.Set(ways[index] + TransitionEvent, events[moves[0].Event]);
            image.Set(ways[index] + TransitionNested, id);
        }
    }

    /// <summary>So heißt der Clip einer Bewegung in Skyrims Bewegungsdaten.</summary>
    public static string NameOf(string mod, FnisMove move) => $"{mod}_{move.Event}";

    private static string Done(FnisSequence sequence) => sequence.Moves[^1].Event + "_DONE";

    private static IEnumerable<(string, string?)> Objects(IEnumerable<string> names) => names.SelectMany(name => ((string, string?)[])[(Load, name), (Draw, name)]);

    /// <summary>Ergänzt Armhaltungen, die neben Gehen und Stehen laufen, nach dem Vorbild des getragenen Korbs.</summary>
    public static void AddArms(HavokImage image, string mod, IReadOnlyList<FnisMove> moves)
    {
        var events = Events(image, moves.SelectMany(move => move.Triggers.Select(trigger => trigger.Event).Prepend(move.Event)).Concat([Load, Draw, Unequip]));
        var maker = new Maker(image, events);
        var basket = Named(image, "CarryRightArmBehavior");
        var clip = image.Target(States(image, basket).Called("RightOffsetCarryBasket", image) + StateGenerator) is { } found && image.Objects("hkbClipGenerator").Contains(found) ? found : throw Unknown();
        foreach (var side in new[] { "Right", "Left" })
        {
            var machine = Named(image, $"Carry{side}ArmBehavior");
            var model = States(image, machine).Called($"{side}OffsetCarryBasket", image);
            var wildcards = (image.Target(machine + MachineWildcards) ?? throw Unknown()) + FirstArray;
            var used = Ids(image, machine);
            var states = image.Extend(machine + MachineStates, ReferenceSize, moves.Count);
            var ways = image.Extend(wildcards, TransitionSize, moves.Count);
            var way = image.Items(wildcards, TransitionSize).FirstOrDefault(item => image.Int(item + TransitionEvent) == EventOf(image, "OffsetBoundStandingStart"), -1) is >= 0 and var start ? start : throw Unknown();
            foreach (var (index, move) in moves.Index())
            {
                var id = NewId(used, move.Event);
                var state = State(image, model, $"{side}_{move.Event}", id, maker.Clip(clip, mod, move, []));
                // Von hier beendet „OffsetStop“ die Haltung wie beim Vorbild.
                image.SetTarget(state + StateTransitions, image.Target(model + StateTransitions));
                if (side == "Right" && move.Objects.Count > 0)
                {
                    image.SetTarget(state + StateEnter, maker.Notify([.. Objects(move.Objects)]));
                    image.SetTarget(state + StateExit, maker.Notify([(Unequip, null)]));
                }

                image.SetTarget(states[index], state);
                image.CopyItem(way, ways[index], TransitionSize);
                image.Set(ways[index] + TransitionEvent, events[move.Event]);
                image.Set(ways[index] + TransitionTarget, id);
            }
        }
    }

    /// <summary>Ergänzt Variablen, die Skripte einer Mod lesen und setzen.</summary>
    public static void AddVariables(HavokImage image, IReadOnlyList<FnisVariable> variables)
    {
        var names = Single(image, "hkbBehaviorGraphStringData") + VariableNames;
        var infos = Single(image, "hkbBehaviorGraphData") + VariableInfos;
        var values = (image.Target(Single(image, "hkbBehaviorGraphData") + VariableValues) ?? throw Unknown()) + FirstArray;
        var known = image.Items(names, StringSize).Select(image.Text).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = variables.DistinctBy(variable => variable.Name, StringComparer.OrdinalIgnoreCase).Where(variable => !known.Contains(variable.Name)).ToList();
        if (image.Items(infos, VariableInfoSize).Count != known.Count || image.Items(values, 4).Count != known.Count)
        {
            throw Unknown();
        }

        AddNames(image, names, missing.Select(variable => variable.Name));
        foreach (var (variable, item) in missing.Zip(image.Extend(infos, VariableInfoSize, missing.Count)))
        {
            image.Set(item + 4, variable.Type);
        }

        foreach (var (variable, item) in missing.Zip(image.Extend(values, 4, missing.Count)))
        {
            image.Set(item, variable.Value);
        }
    }

    private static int Named(HavokImage image, string machine) =>
        image.Objects("hkbStateMachine").Where(item => image.Text(item + NodeName) == machine).ToList() is [var one] ? one : throw Unknown();

    private static List<int> States(HavokImage image, int machine) =>
        image.Items(machine + MachineStates, ReferenceSize).Select(entry => image.Target(entry) ?? throw Unknown()).ToList();

    private static int Called(this List<int> states, string name, HavokImage image) => states.Where(state => image.Text(state + StateName) == name).ToList() is [var one] ? one : throw Unknown();

    private static HashSet<int> Ids(HavokImage image, int machine) => States(image, machine).Select(state => image.Int(state + StateId)).ToHashSet();

    private static IEnumerable<(int Array, int Index, int Item)> Transitions(HavokImage image) => image.Objects("hkbStateMachineTransitionInfoArray")
        .SelectMany(array => image.Items(array + FirstArray, TransitionSize).Select((item, index) => (array, index, item)));

    private static int EventOf(HavokImage image, string name) => image.Items(Single(image, "hkbBehaviorGraphStringData") + FirstArray, StringSize).FindIndex(item => image.Text(item) == name);

    private static Dictionary<string, int> Events(HavokImage image, IEnumerable<string> names)
    {
        var list = names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return list.Zip(AddEvents(image, list)).ToDictionary(pair => pair.First, pair => pair.Second, StringComparer.OrdinalIgnoreCase);
    }

    private static int State(HavokImage image, int model, string name, int id, int generator)
    {
        var state = image.Clone(model, StateSize);
        foreach (var link in new[] { Binding, StateEnter, StateExit, StateTransitions })
        {
            image.SetTarget(state + link, null);
        }

        image.Clear(state + StateListeners);
        image.SetText(state + StateName, name);
        image.Set(state + StateId, id);
        image.Set(state + StateChance, 1f);
        image.Set(state + StateEnabled, (byte)1);
        image.SetTarget(state + StateGenerator, generator);
        return state;
    }

    /// <summary>Legt die kleinen Bausteine an und benutzt gleiche mehrfach.</summary>
    private sealed class Maker(HavokImage image, Dictionary<string, int> events)
    {
        private readonly Dictionary<string, int> _models = [];
        private readonly Dictionary<float, int> _effects = [];
        private readonly Dictionary<string, int> _payloads = new(StringComparer.OrdinalIgnoreCase);

        private int Copy(string type, int size)
        {
            if (!_models.TryGetValue(type, out var model))
            {
                model = _models[type] = image.Objects(type).FirstOrDefault(-1) is >= 0 and var first ? first : throw Unknown();
            }

            return image.Clone(model, size);
        }

        public int NewList(string type)
        {
            var list = Copy(type, ArraySize);
            image.Clear(list + FirstArray);
            return list;
        }

        public int Effect(float seconds)
        {
            if (!_effects.TryGetValue(seconds, out var effect))
            {
                var model = image.Objects("hkbBlendingTransitionEffect").FirstOrDefault(item => image.Text(item + NodeName) == "0.5secondBlend", -1);
                effect = _effects[seconds] = image.Clone(model >= 0 ? model : throw Unknown(), EffectSize);
                image.SetText(effect + NodeName, $"NordCore_{(int)(seconds * 1000)}");
                image.Set(effect + EffectDuration, seconds);
            }

            return effect;
        }

        public int? Notify(IReadOnlyList<(string Event, string? Text)> entries)
        {
            if (entries.Count == 0)
            {
                return null;
            }

            var list = NewList("hkbStateMachineEventPropertyArray");
            foreach (var (item, entry) in image.Extend(list + FirstArray, NotifySize, entries.Count).Zip(entries))
            {
                image.Set(item, events[entry.Event]);
                if (entry.Text is { } text)
                {
                    if (!_payloads.TryGetValue(text, out var payload))
                    {
                        payload = _payloads[text] = Copy("hkbStringEventPayload", PayloadSize);
                        image.SetText(payload + PayloadText, text);
                    }

                    image.SetTarget(item + NotifyPayload, payload);
                }
            }

            return list;
        }

        /// <param name="triggers">Zusätzliche Ereignisse. Negative Zeiten zählen vom Ende der Bewegung.</param>
        public int Clip(int model, string mod, FnisMove move, IReadOnlyList<(float Time, string Event)> triggers)
        {
            var clip = image.Clone(model, ClipSize);
            image.SetText(clip + ClipName, NameOf(mod, move));
            image.SetText(clip + ClipFile, move.File);
            image.Set(clip + ClipSpeed, 1f);
            image.Set(clip + ClipMode, (byte)(move.Has("a") ? 0 : 1));
            image.SetTarget(clip + Binding, null);
            image.SetTarget(clip + ClipTriggers, null);
            triggers = [.. move.Triggers.Select(trigger => (trigger.Time, trigger.Event)), .. triggers];
            if (triggers.Count > 0)
            {
                var list = NewList("hkbClipTriggerArray");
                foreach (var (item, trigger) in image.Extend(list + FirstArray, TriggerSize, triggers.Count).Zip(triggers))
                {
                    image.Set(item, trigger.Time);
                    image.Set(item + TriggerEvent, events[trigger.Event]);
                    image.Set(item + TriggerFromEnd, (byte)(trigger.Time < 0 ? 1 : 0));
                }

                image.SetTarget(clip + ClipTriggers, list);
            }

            return clip;
        }
    }
}
