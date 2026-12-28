using System.Text;
using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>
/// Eine von Skyrims Verhaltensdateien, in die mehrere Mods ihre Änderungen eintragen. Listen merken sich, was schon in Skyrim stand:
/// So trifft jede Mod die Stelle, die sie meint, auch wenn eine andere davor etwas ergänzt hat.
/// </summary>
internal sealed partial class BehaviorMerge
{
    /// <param name="Origin">Platz in Skyrims eigener Liste oder -1, wenn eine Mod den Eintrag ergänzt hat.</param>
    private sealed record Slot(int Origin)
    {
        public object? Value { get; set; }

        public bool IsGone { get; set; }
    }

    // Diese Listen gehören zusammen: Der dritte Eintrag der einen beschreibt den dritten der anderen.
    private static readonly (string Class, string Names, string Data, string[] Lists, string Values)[] Parallel =
    [
        ("hkbBehaviorGraphStringData", "eventNames", "hkbBehaviorGraphData", ["eventInfos"], ""),
        ("hkbBehaviorGraphStringData", "variableNames", "hkbBehaviorGraphData", ["variableInfos"], "variableInitialValues"),
        ("hkbBehaviorGraphStringData", "characterPropertyNames", "hkbBehaviorGraphData", ["characterPropertyInfos"], ""),
        ("hkbCharacterStringData", "characterPropertyNames", "hkbCharacterData", ["characterPropertyInfos"], "characterPropertyValues"),
        ("hkbCharacterStringData", "animationNames", "", [], ""),
    ];

    private readonly HavokObject _root;
    private readonly IReadOnlyList<HavokObject> _all;
    private readonly Dictionary<string, HavokObject> _objects = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(HavokObject Owner, int Member), List<Slot>> _lists = [];

    /// <param name="first">Die Nummer des ersten Objekts.</param>
    /// <param name="wanted">Welche Klasse die Patches unter welcher Nummer erwarten.</param>
    /// <exception cref="InvalidDataException">Die Datei ist beschädigt.</exception>
    public BehaviorMerge(byte[] file, int first, IReadOnlyCollection<(string Id, string Class)> wanted)
    {
        (_root, _all) = HavokPackfile.ReadAll(file);
        var order = Numbered(_root, _all);
        var numbers = wanted.Where(item => item.Class != "" && IsNumber(item.Id)).Select(item => (Number: int.Parse(item.Id[1..]), item.Class)).ToList();
        // Ändert ein Update des Spiels die Datei, verschiebt sich höchstens der Anfang. Dann verraten ihn die Klassen.
        const int farthest = 30;
        first = Enumerable.Range(0, (2 * farthest) + 1).Select(step => first + (step % 2 == 0 ? step / 2 : -(step + 1) / 2))
            .OrderByDescending(start => numbers.Count(item => item.Number - start is >= 0 and var at && at < order.Count && order[at].Type.Name == item.Class)).First();
        foreach (var (index, item) in order.Index())
        {
            _objects.Add($"#{first + index}", item);
        }
    }

    [GeneratedRegex(@"^\$(?<list>eventID|variableID)\[(?<name>[^\]]+)\]\$$", RegexOptions.IgnoreCase)]
    private static partial Regex Named();

    private static bool IsNumber(string id) => id.Length is > 1 and < 9 && id[0] == '#' && id.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0;

    // #0085 und #85 meinen dasselbe.
    private static string Key(string id) => IsNumber(id) ? $"#{int.Parse(id[1..])}" : id;

    /// <summary>Zählt die Objekte so, wie hkxcmd sie in seinen Textdateien nummeriert: rückwärts und jedes gleich mit allem, worauf es verweist.</summary>
    internal static List<HavokObject> Numbered(HavokObject root, IReadOnlyList<HavokObject> all)
    {
        var result = new List<HavokObject> { root };
        var known = new HashSet<HavokObject> { root };
        var open = new Stack<HavokObject>();
        foreach (var start in all.Reverse())
        {
            open.Push(start);
            while (open.TryPop(out var item))
            {
                if (known.Add(item))
                {
                    result.Add(item);
                    Push(item);
                }
            }
        }

        return result;

        void Push(HavokObject item)
        {
            foreach (var (member, value) in item.Type.Members.Zip(item.Values))
            {
                foreach (var part in value is object?[] list ? list : [value])
                {
                    if (part is HavokObject other)
                    {
                        if (member.Kind == HavokKind.Reference)
                        {
                            open.Push(other);
                        }
                        else
                        {
                            Push(other);
                        }
                    }
                }
            }
        }
    }

    /// <summary>Legt ein neues Objekt an. Seinen Inhalt bekommt es erst mit <see cref="Change"/>, denn neue Objekte verweisen aufeinander.</summary>
    /// <exception cref="InvalidDataException">Die Klasse ist unbekannt oder die Nummer vergeben.</exception>
    public void Add(string id, string type)
    {
        var known = HavokClasses.All.GetValueOrDefault(type) ?? throw new InvalidDataException($"Die Klasse „{type}“ kennt NordCore nicht.");
        if (!_objects.TryAdd(Key(id), new HavokObject(known)))
        {
            throw new InvalidDataException($"Das Objekt {id} gibt es doppelt.");
        }
    }

    public bool Has(string id) => _objects.ContainsKey(Key(id));

    /// <exception cref="InvalidDataException">Dieses Objekt gibt es nicht oder es ist ein anderes, als der Patch erwartet.</exception>
    public HavokObject Find(string id, string type = "")
    {
        var found = _objects.GetValueOrDefault(Key(id)) ?? throw new InvalidDataException($"Das Objekt {id} fehlt.");
        return type == "" || found.Type.Name == type ? found : throw new InvalidDataException($"{id} ist {found.Type.Name} und nicht {type}.");
    }

    /// <summary>Übernimmt alles, was sich zwischen den beiden Fassungen unterscheidet.</summary>
    /// <param name="old">Der Stand, von dem die Mod ausgeht, oder null, wenn alles neu ist.</param>
    /// <exception cref="InvalidDataException">Die Änderung passt nicht zur Datei.</exception>
    public void Change(HavokObject target, PatchNode? old, PatchNode now)
    {
        foreach (var part in now.Items.Where(item => item.Tag == "hkparam"))
        {
            var index = IndexOf(target, part.Name);
            if (index < 0)
            {
                throw new InvalidDataException($"{target.Type.Name} hat kein Feld „{part.Name}“.");
            }

            if (!target.Type.Members[index].IsSkipped)
            {
                SetMember(target, index, old?.Items.FirstOrDefault(item => item.Name == part.Name), part);
            }
        }
    }

    /// <summary>Führt eine Änderung im Format von Pandora aus. Plätze in Listen meinen Skyrims eigene Einträge.</summary>
    /// <exception cref="InvalidDataException">Die Stelle gibt es nicht oder der Inhalt passt nicht dazu.</exception>
    public void Edit(PandoraEdit edit)
    {
        var target = Find(edit.Id);
        for (var step = 0; ; step++)
        {
            var name = edit.Path[step];
            var index = IndexOf(target, name);
            if (index < 0)
            {
                throw new InvalidDataException($"{target.Type.Name} hat kein Feld „{name}“.");
            }

            var member = target.Type.Members[index];
            var place = step + 1 < edit.Path.Length && Place(edit.Path[step + 1]) is { } number ? number : (int?)null;
            var isLast = step + (place is null ? 1 : 2) == edit.Path.Length;
            if (member.IsArray && isLast)
            {
                EditList(ListOf(target, index), member, place, edit);
                return;
            }

            if (!isLast && member.Kind == HavokKind.Struct)
            {
                step += place is null ? 0 : 1;
                target = member.IsArray ? SlotAt(ListOf(target, index), place ?? -1).Value as HavokObject ?? throw Unfitting(member)
                    : (HavokObject)(target.Values[index] ??= new HavokObject(member.Struct!));
                continue;
            }

            if (!isLast || edit.Kind != EditKind.Replace)
            {
                throw Unfitting(member);
            }

            if (edit.Skip is null)
            {
                SetMember(target, index, null, Inner(edit.Content));
            }
            else
            {
                // Hier wird nur ein Teil des Textes ausgetauscht.
                var text = target.Values[index] is byte[] known && member.Kind == HavokKind.Text ? Encoding.UTF8.GetString(known) : throw Unfitting(member);
                var (from, to) = edit.Content.Items is [var first, var second] ? (first.Text, second.Text) : throw Unfitting(member);
                var at = edit.Skip <= text.Length ? text.IndexOf(from, edit.Skip.Value, StringComparison.Ordinal) : -1;
                target.Values[index] = at >= 0 ? PatchText.Bytes(text[..at] + to + text[(at + from.Length)..]) : throw new InvalidDataException($"„{from}“ steht nicht in „{text}“.");
            }

            return;
        }

        static int? Place(string text) => text.StartsWith("Element", StringComparison.OrdinalIgnoreCase) && int.TryParse(text.AsSpan("Element".Length), out var number) ? number : null;

        // Der neue Inhalt eines Feldes steht noch einmal in einem hkparam mit demselben Namen.
        static PatchNode Inner(PatchNode node) => node.Items is [{ Tag: "hkparam" } only] ? only : node;
    }

    private static Slot SlotAt(List<Slot> list, int origin) => list.FirstOrDefault(slot => slot.Origin == origin) ?? throw new InvalidDataException($"Den Eintrag {origin} gibt es nicht.");

    private void EditList(List<Slot> list, HavokMember member, int? place, PandoraEdit edit)
    {
        var content = edit.Content.Items is [{ Tag: "hkparam" } only] ? only : edit.Content;
        var isText = member.Kind is not (HavokKind.Struct or HavokKind.Text);
        if (edit.Kind == EditKind.Replace && place is null && edit.Skip is null)
        {
            ChangeList(list, member, null, content);
            return;
        }

        if (isText && place is null && edit.Kind != EditKind.Append)
        {
            EditWords(list, member, edit);
            return;
        }

        var entries = Entries(content, member);
        switch (edit.Kind)
        {
            case EditKind.Remove:
                SlotAt(list, place ?? throw Unfitting(member)).IsGone = true;
                break;
            case EditKind.Replace:
                var slot = SlotAt(list, place!.Value);
                (slot.IsGone, slot.Value) = (false, Fresh(member, entries is [var entry] ? entry : throw Unfitting(member)));
                break;
            default:
                // Eingefügt wird vor dem genannten Eintrag, angehängt immer am Ende.
                var at = edit.Kind == EditKind.Insert && place is { } origin ? list.IndexOf(SlotAt(list, origin)) : list.Count;
                list.InsertRange(at, entries.Select(item => new Slot(-1) { Value = Fresh(member, item) }));
                break;
        }
    }

    // Zahlen und Verweise stehen bei Pandora als ein Text da. Welcher Eintrag gemeint ist, sagen dessen Wortlaut und die Stelle im Text.
    private void EditWords(List<Slot> list, HavokMember member, PandoraEdit edit)
    {
        var live = list.Where(slot => !slot.IsGone && slot.Origin >= 0).ToList();
        if (edit.Kind == EditKind.Insert)
        {
            // Jeder Verweis belegt „#0123“ und ein Leerzeichen, andere Längen lassen sich nicht sicher zuordnen.
            const int width = 6;
            var at = member.Kind == HavokKind.Reference && edit.Skip is { } skip && skip % width == 0 && skip / width <= live.Count ? skip / width : throw Unfitting(member);
            list.InsertRange(at == live.Count ? list.Count : list.IndexOf(live[at]), Entries(edit.Content, member).Select(item => new Slot(-1) { Value = Fresh(member, item) }));
            return;
        }

        var (from, to) = edit.Kind == EditKind.Remove ? (edit.Content, null) : edit.Content.Items is [var first, var second] ? (first, second) : throw Unfitting(member);
        var wanted = Entries(from, member).Select(entry => Fresh(member, entry)).ToList();
        var start = Enumerable.Range(0, Math.Max(0, live.Count - wanted.Count + 1)).Select(at => (int?)at)
            .FirstOrDefault(at => wanted.Index().All(item => Same(live[at!.Value + item.Index].Value, item.Item))) ?? throw new InvalidDataException($"„{from.Text}“ steht nicht in „{member.Name}“.");
        var fresh = to is null ? [] : Entries(to, member).Select(entry => Fresh(member, entry)).ToList();
        foreach (var (index, slot) in live.Skip(start).Take(wanted.Count).Index())
        {
            if (index < fresh.Count)
            {
                slot.Value = fresh[index];
            }
            else
            {
                slot.IsGone = true;
            }
        }

        if (fresh.Count > wanted.Count)
        {
            list.InsertRange(list.IndexOf(live[start + wanted.Count - 1]) + 1, fresh.Skip(wanted.Count).Select(value => new Slot(-1) { Value = value }));
        }

        static bool Same(object? left, object? right) => left is byte[] one && right is byte[] other ? one.AsSpan().SequenceEqual(other) : ReferenceEquals(left, right);
    }

    private void SetMember(HavokObject target, int index, PatchNode? old, PatchNode now)
    {
        var member = target.Type.Members[index];
        if (old is not null && old.Whole == now.Whole)
        {
            return;
        }

        if (member.IsArray)
        {
            ChangeList(ListOf(target, index), member, old, now);
        }
        else if (member.Kind == HavokKind.Struct)
        {
            Change((HavokObject)(target.Values[index] ??= new HavokObject(member.Struct!)), old?.Items.FirstOrDefault(), now.Items is [var only] ? only : throw Unfitting(member));
        }
        else
        {
            target.Values[index] = Value(member, now.Text);
        }
    }

    private List<Slot> ListOf(HavokObject target, int index)
    {
        if (!_lists.TryGetValue((target, index), out var list))
        {
            var size = target.Type.Members[index].Size;
            IEnumerable<object?> items = target.Values[index] switch
            {
                byte[] numbers => numbers.Chunk(size),
                object?[] values => values,
                _ => [],
            };
            _lists.Add((target, index), list = items.Select((value, at) => new Slot(at) { Value = value }).ToList());
        }

        return list;
    }

    private void ChangeList(List<Slot> list, HavokMember member, PatchNode? old, PatchNode now)
    {
        var added = Entries(now, member);
        if (old is null)
        {
            list.Clear();
            list.AddRange(added.Select(entry => new Slot(-1) { Value = Fresh(member, entry) }));
            return;
        }

        var before = Entries(old, member);
        if (before.Count != list.Count(slot => slot.Origin >= 0))
        {
            throw new InvalidDataException($"Die Liste „{member.Name}“ hat {list.Count(slot => slot.Origin >= 0)} Einträge, der Patch erwartet {before.Count}.");
        }

        var origins = list.Where(slot => slot.Origin >= 0).ToDictionary(slot => slot.Origin);
        // Hinter diesem Platz geht es weiter. Was andere Mods dort schon ergänzt haben, bleibt davor.
        var next = Behind(0);
        foreach (var (from, to) in Pairs(before, added))
        {
            if (from < 0)
            {
                list.Insert(next++, new Slot(-1) { Value = Fresh(member, added[to]) });
                continue;
            }

            var slot = origins[from];
            if (to < 0)
            {
                slot.IsGone = true;
            }
            else if (before[from].Text != added[to].Text)
            {
                if (slot is { IsGone: false, Value: HavokObject part } && member.Kind == HavokKind.Struct)
                {
                    Change(part, before[from].Node, added[to].Node!);
                }
                else
                {
                    (slot.IsGone, slot.Value) = (false, Fresh(member, added[to]));
                }
            }

            next = Behind(list.IndexOf(slot) + 1);
        }

        int Behind(int at)
        {
            while (at < list.Count && list[at].Origin < 0)
            {
                at++;
            }

            return at;
        }
    }

    private sealed record Entry(string Text, int Key, PatchNode? Node);

    private static List<Entry> Entries(PatchNode node, HavokMember member) => member.Kind is HavokKind.Struct or HavokKind.Text
        ? node.Items.Select(item => new Entry(item.Whole, item.Key, item)).ToList()
        : PatchText.Words(node, member).Select(word => new Entry(word.Text, word.Key, null)).ToList();

    /// <summary>Ordnet die Einträge zweier Fassungen einander zu. -1 heißt: nur in der anderen vorhanden.</summary>
    private static IEnumerable<(int From, int To)> Pairs(List<Entry> before, List<Entry> after)
    {
        var known = after.Index().Where(item => item.Item.Key >= 0).ToDictionary(item => item.Item.Key, item => item.Index);
        var (from, to) = (0, 0);
        foreach (var (index, entry) in before.Index())
        {
            if (entry.Key >= 0 && known.TryGetValue(entry.Key, out var match) && match >= to)
            {
                foreach (var pair in Between(from, index, to, match))
                {
                    yield return pair;
                }

                yield return (index, match);
                (from, to) = (index + 1, match + 1);
            }
        }

        foreach (var pair in Between(from, before.Count, to, after.Count))
        {
            yield return pair;
        }

        // Dazwischen hat der Patch etwas ausgetauscht. Was gleich blieb, sucht die längste gemeinsame Folge, der Rest gehört der Reihe nach zusammen.
        IEnumerable<(int, int)> Between(int first, int end, int start, int stop)
        {
            var (rows, columns) = (end - first, stop - start);
            var same = new int[rows + 1, columns + 1];
            for (var row = rows - 1; row >= 0; row--)
            {
                for (var column = columns - 1; column >= 0; column--)
                {
                    same[row, column] = before[first + row].Text == after[start + column].Text ? same[row + 1, column + 1] + 1
                        : Math.Max(same[row + 1, column], same[row, column + 1]);
                }
            }

            var (x, y) = (0, 0);
            while (x < rows || y < columns)
            {
                var (oldRun, newRun) = (x, y);
                while (x < rows && y < columns && before[first + x].Text != after[start + y].Text)
                {
                    if (same[x + 1, y] >= same[x, y + 1])
                    {
                        x++;
                    }
                    else
                    {
                        y++;
                    }
                }

                var isEqual = x < rows && y < columns;
                (x, y) = isEqual ? (x, y) : (rows, columns);
                for (; oldRun < x || newRun < y; oldRun++, newRun++)
                {
                    yield return (oldRun < x ? first + oldRun : -1, newRun < y ? start + newRun : -1);
                }

                if (isEqual)
                {
                    yield return (first + x++, start + y++);
                }
            }
        }
    }

    private object? Fresh(HavokMember member, Entry entry)
    {
        if (member.Kind != HavokKind.Struct)
        {
            return Value(member, entry.Node?.Text ?? entry.Text);
        }

        var result = new HavokObject(member.Struct!);
        Change(result, null, entry.Node!);
        return result;
    }

    private object? Value(HavokMember member, string text) => member.Kind switch
    {
        // Dieses Zeichen steht bei hkxcmd für „kein Text“.
        HavokKind.Text => text is "" or "\u2400" ? null : PatchText.Bytes(text),
        HavokKind.Reference => text is "null" or "" ? null : Find(text),
        _ when Named().Match(text) is { Success: true } match => BitConverter.GetBytes(Number(match.Groups["list"].Value, match.Groups["name"].Value))[..member.Size],
        _ => PatchText.Number(member, text),
    };

    private int Number(string list, string name)
    {
        var isEvent = list.Equals("eventID", StringComparison.OrdinalIgnoreCase);
        var names = Names("hkbBehaviorGraphStringData", isEvent ? "eventNames" : "variableNames") ?? throw new InvalidDataException($"Hier gibt es keine Namen für „{name}“.");
        var gone = Doubled(names).ToHashSet();
        var index = names.Where(slot => !slot.IsGone && !gone.Contains(slot)).ToList().FindIndex(slot => name.Equals(TextOf(slot), StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            return index;
        }

        if (!isEvent)
        {
            throw new InvalidDataException($"Die Variable „{name}“ fehlt.");
        }

        // Das Ereignis löst eine andere Datei aus, diese hier kennt es noch nicht.
        names.Add(new Slot(-1) { Value = PatchText.Bytes(name) });
        return Number(list, name);
    }

    private static string TextOf(Slot slot) => slot.Value is byte[] text ? Encoding.UTF8.GetString(text) : "";

    private List<Slot>? Names(string type, string member) => Only(type) is { } owner ? ListOf(owner, IndexOf(owner, member)) : null;

    private HavokObject? Only(string type) => _all.FirstOrDefault(item => item.Type.Name == type);

    // Diese Felder heißen in den Textdateien von hkxcmd anders als im Spiel.
    private static int IndexOf(HavokObject owner, string member)
    {
        var name = (owner.Type.Name, member) switch
        {
            ("BSRagdollContactListenerModifier", "event") => "contactEvent",
            ("BSRagdollContactListenerModifier", "anotherBoneIndex") or ("hkbRigidBodyRagdollControlsModifier", "axisOfRotation") => "bones",
            _ => member,
        };
        return Array.FindIndex(owner.Type.Members, item => item.Name == name);
    }

    /// <summary>Schreibt die Datei mit allen Änderungen.</summary>
    /// <exception cref="InvalidDataException">Zusammengehörige Listen passen nicht mehr zueinander.</exception>
    public byte[] Finish()
    {
        foreach (var (type, member, data, lists, values) in Parallel)
        {
            if (Names(type, member) is not { } names)
            {
                continue;
            }

            var partners = new List<(List<Slot> List, HavokClass Type)>();
            var owner = data == "" ? null : Only(data);
            if (owner is not null)
            {
                partners.AddRange(lists.Select(list => IndexOf(owner, list)).Select(index => (ListOf(owner, index), owner.Type.Members[index].Struct!)));
                if (values != "" && owner.Values[IndexOf(owner, values)] is HavokObject set)
                {
                    var index = IndexOf(set, "wordVariableValues");
                    partners.Add((ListOf(set, index), set.Type.Members[index].Struct!));
                }
            }

            Align(names, partners);
        }

        foreach (var ((owner, index), list) in _lists)
        {
            var live = list.Where(slot => !slot.IsGone).Select(slot => slot.Value).ToArray();
            owner.Values[index] = live.Length == 0 ? null : owner.Type.Members[index].Kind == HavokKind.Value ? live.SelectMany(value => (byte[])value!).ToArray() : live;
        }

        return HavokPackfile.Write(_root);
    }

    private static void Align(List<Slot> names, List<(List<Slot> List, HavokClass Type)> partners)
    {
        var live = names.Where(slot => !slot.IsGone).ToList();
        var gone = Doubled(names).ToHashSet();
        foreach (var (partner, type) in partners)
        {
            var slots = partner.Where(slot => !slot.IsGone).ToList();
            if (slots.Count > live.Count)
            {
                throw new InvalidDataException("Zu einer Beschreibung fehlt der Name.");
            }

            for (var missing = live.Count - slots.Count; missing > 0; missing--)
            {
                var filler = new Slot(-1) { Value = new HavokObject(type) };
                partner.Add(filler);
                slots.Add(filler);
            }

            foreach (var (name, slot) in live.Zip(slots))
            {
                slot.IsGone = gone.Contains(name);
            }
        }

        foreach (var slot in gone)
        {
            slot.IsGone = true;
        }
    }

    // Bringen zwei Mods denselben Namen mit, zählt nur der erste. Sonst wüsste das Spiel nicht, welcher gemeint ist.
    private static List<Slot> Doubled(List<Slot> names)
    {
        var live = names.Where(slot => !slot.IsGone).ToList();
        var known = live.Where(slot => slot.Origin >= 0).Select(TextOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return live.Where(slot => slot.Origin < 0 && !known.Add(TextOf(slot))).ToList();
    }

    private static InvalidDataException Unfitting(HavokMember member) => new($"Die Angaben zu „{member.Name}“ passen nicht.");
}
