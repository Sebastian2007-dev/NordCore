namespace NordCore.Core;

/// <param name="Event">Mit diesem Ereignis beginnt die Bewegung.</param>
/// <param name="File">Die Datei, vom Ordner der Figur aus gesehen, etwa „Animations\IdleWave.hkx“.</param>
internal sealed record Clip(string Event, string File, bool Loop, float Speed);

/// <summary>
/// Trägt eigene Bewegungen in die Verhaltensdateien der Figuren ein. Vorbild ist das Winken aus Skyrim: Jede neue Bewegung bekommt dieselben
/// Einträge wie „IdleWave“ und beginnt und endet deshalb genauso. Es ist egal, ob die Dateien aus Skyrim, einer Mod oder von Pandora stammen.
/// </summary>
internal static class BehaviorPatch
{
    internal const string Folder = "meshes/actors/character/";
    internal const string Moves = Folder + "behaviors/mt_behavior.hkx";
    private const string Master = Folder + "behaviors/0_master.hkx";

    private const string Model = "IdleWave";
    internal const int OwnStates = 0x4000_0000;

    // So liegen die Angaben in den Objekten der Special Edition.
    internal const int StringSize = 8, ReferenceSize = 8, EventSize = 4, TransitionSize = 72, StateSize = 120, ClipSize = 272;
    internal const int FirstArray = 16, AnimationNames = 48, EventInfos = 64;
    internal const int MachineStates = 144;
    internal const int StateGenerator = 88, StateName = 96, StateId = 104;
    internal const int ClipName = 56, ClipFile = 72, ClipTriggers = 80, ClipSpeed = 100, ClipMode = 114;
    internal const int TransitionEvent = 48, TransitionState = 60;

    /// <summary>Diese Dateien ändert <see cref="Apply"/>.</summary>
    public static IReadOnlyList<string> Files { get; } = [Moves, Master, Folder + "characters/defaultmale.hkx", Folder + "characters female/defaultfemale.hkx"];

    /// <exception cref="InvalidDataException">Die Datei ist beschädigt oder eine Mod hat sie zu stark verändert.</exception>
    public static byte[] Apply(string file, byte[] content, IReadOnlyList<Clip> clips)
    {
        var image = new HavokImage(content);
        if (file == Moves)
        {
            AddClips(image, clips);
        }
        else if (file == Master)
        {
            AddEvents(image, clips.Select(clip => clip.Event));
        }
        else
        {
            AddNames(image, Single(image, "hkbCharacterStringData") + AnimationNames, clips.Select(clip => clip.File));
        }

        return image.Write();
    }

    internal static InvalidDataException Unknown() => new("Eine Mod hat Skyrims Bewegungen so verändert, dass NordCore keine eigenen ergänzen kann.");

    internal static int Single(HavokImage image, string type) => image.Objects(type).ToList() is [var one] ? one : throw Unknown();

    // Liefert zu jedem Namen seine Nummer in der Liste.
    internal static List<int> AddNames(HavokImage image, int array, IEnumerable<string> names)
    {
        var known = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (index, item) in image.Items(array, StringSize).Index())
        {
            known.TryAdd(image.Text(item) ?? "", index);
        }

        var count = image.Items(array, StringSize).Count;
        var wanted = names.ToList();
        var missing = wanted.Distinct(StringComparer.OrdinalIgnoreCase).Where(name => !known.ContainsKey(name)).ToList();
        foreach (var (index, item) in image.Extend(array, StringSize, missing.Count).Index())
        {
            image.SetText(item, missing[index]);
            known[missing[index]] = count + index;
        }

        return wanted.Select(name => known[name]).ToList();
    }

    internal static List<int> AddEvents(HavokImage image, IEnumerable<string> events)
    {
        var names = Single(image, "hkbBehaviorGraphStringData") + FirstArray;
        var infos = Single(image, "hkbBehaviorGraphData") + EventInfos;
        var before = image.Items(names, StringSize).Count;
        if (image.Items(infos, EventSize).Count != before)
        {
            throw Unknown();
        }

        var numbers = AddNames(image, names, events);
        image.Extend(infos, EventSize, image.Items(names, StringSize).Count - before);
        return numbers;
    }

    private static void AddClips(HavokImage image, IReadOnlyList<Clip> clips)
    {
        var state = image.Objects("hkbStateMachineStateInfo").Where(item => image.Text(item + StateName) == Model).ToList() is [var found] ? found : throw Unknown();
        var generator = image.Target(state + StateGenerator) is { } clip1 && image.Objects("hkbClipGenerator").Contains(clip1) ? clip1 : throw Unknown();
        var machine = image.Objects("hkbStateMachine")
            .Where(item => image.Items(item + MachineStates, ReferenceSize).Any(entry => image.Target(entry) == state)).ToList() is [var owner] ? owner : throw Unknown();
        var used = image.Items(machine + MachineStates, ReferenceSize).Select(entry => image.Int((image.Target(entry) ?? throw Unknown()) + StateId)).ToHashSet();

        var number = AddNames(image, Single(image, "hkbBehaviorGraphStringData") + FirstArray, [Model])[0];
        var way = image.Objects("hkbStateMachineTransitionInfoArray")
            .SelectMany(array => image.Items(array + FirstArray, TransitionSize).Select((item, index) => (Array: array, Index: index, Item: item)))
            .Where(entry => image.Int(entry.Item + TransitionEvent) == number && image.Int(entry.Item + TransitionState) == image.Int(state + StateId)).ToList() is [var one] ? one : throw Unknown();

        var events = AddEvents(image, clips.Select(clip => clip.Event));
        var states = image.Extend(machine + MachineStates, ReferenceSize, clips.Count);
        var transitions = image.Extend(way.Array + FirstArray, TransitionSize, clips.Count);
        var model = image.Items(way.Array + FirstArray, TransitionSize)[way.Index];
        foreach (var (index, clip) in clips.Index())
        {
            var id = NewId(used, clip.Event);
            var play = image.Clone(generator, ClipSize);
            image.SetText(play + ClipName, clip.Event);
            image.SetText(play + ClipFile, clip.File);
            image.Set(play + ClipSpeed, clip.Speed);
            if (clip.Loop)
            {
                // Der Auslöser am Ende der Bewegung würde sie beenden.
                image.SetTarget(play + ClipTriggers, null);
                image.Set(play + ClipMode, (byte)1);
            }

            var own = image.Clone(state, StateSize);
            image.SetText(own + StateName, clip.Event);
            image.Set(own + StateId, id);
            image.SetTarget(own + StateGenerator, play);
            image.SetTarget(states[index], own);
            image.CopyItem(model, transitions[index], TransitionSize);
            image.Set(transitions[index] + TransitionEvent, events[index]);
            image.Set(transitions[index] + TransitionState, id);
        }
    }

    internal static int NewId(HashSet<int> used, string name)
    {
        var id = OwnStates | (int)(Hash(name) & (OwnStates - 1));
        while (!used.Add(id))
        {
            id = OwnStates | ((id + 1) & (OwnStates - 1));
        }

        return id;
    }

    // Bleibt für dieselbe Bewegung immer gleich, denn Spielstände merken sich die Nummer.
    private static uint Hash(string text) => text.ToLowerInvariant().Aggregate(2166136261u, (hash, letter) => (hash ^ letter) * 16777619u);
}
