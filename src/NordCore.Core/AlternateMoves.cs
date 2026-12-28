using System.Text;

namespace NordCore.Core;

/// <param name="Mod">Nummer der Mod.</param>
/// <param name="Group">Nummer der Gruppe.</param>
/// <param name="Base">Mit diesem Wert der Variable beginnt der Ersatz dieser Mod. 0 steht für Skyrims eigene Bewegung.</param>
internal sealed record AlternateSet(int Mod, int Group, int Base, int Count, FnisAlternatives Source);

/// <summary>
/// Ersatz für Skyrims Bewegungen, zwischen dem Skripte im Spiel wechseln. Jede betroffene Bewegung bekommt einen Auswahlpunkt davor.
/// Er liest eine Variable und spielt danach die ursprüngliche Bewegung oder den Ersatz einer Mod.
/// </summary>
internal sealed class AlternateMoves
{
    public const string Variable = "FNISaa";
    public const int MostMoves = 10;
    private const int MostMods = 30, MostSets = 128;
    private const string Prefix = "Animations\\";

    private static readonly Lazy<List<(string Name, string[] Files)>> Table = new(() =>
    {
        using var reader = new StreamReader(typeof(AlternateMoves).Assembly.GetManifestResourceStream("NordCore.Core.AnimationGroups.txt")!);
        return reader.ReadToEnd().ReplaceLineEndings("\n").Split('\n').Where(line => line.Length > 0 && line[0] != '#')
            .Select(line => line.Split(' ')).Select(words => (words[0], words[1..])).ToList();
    });

    // Der Dateiname ohne Endung, vom Ordner „Animations“ aus gesehen.
    private static readonly Lazy<Dictionary<string, int>> GroupOf = new(() => Table.Value.Index().SelectMany(group => group.Item.Files.Select(file => (file, group.Index)))
        .ToDictionary(item => item.file, item => item.Index, StringComparer.OrdinalIgnoreCase));

    public static IReadOnlyList<string> Groups { get; } = Table.Value.Select(group => group.Name).ToList();

    public List<string> Prefixes { get; } = [];

    /// <summary>Nach Gruppen geordnet, so erwarten es die Skripte.</summary>
    public List<AlternateSet> Sets { get; private set; } = [];

    /// <summary>Ändert sich, sobald andere Mods dabei sind.</summary>
    public int Checksum { get; private set; }

    /// <param name="skipped">Bekommt, was nicht mehr hineinpasst oder unbekannt ist.</param>
    public static AlternateMoves Of(IEnumerable<FnisAlternatives> all, Action<string, string> skipped)
    {
        var result = new AlternateMoves();
        var found = new List<(int Mod, int Group, FnisAlternatives Source)>();
        foreach (var source in all.Where(source => source.Sets.Count > 0))
        {
            var mod = result.Prefixes.FindIndex(prefix => prefix.Equals(source.Prefix, StringComparison.OrdinalIgnoreCase));
            if (source.Prefix == "" || mod >= 0 || result.Prefixes.Count == MostMods)
            {
                skipped(source.Mod, source.Prefix == "" ? "Das Kürzel fehlt." : mod >= 0 ? $"Das Kürzel „{source.Prefix}“ verwendet schon eine andere Mod." : "Mehr Mods dieser Art kann Skyrim nicht unterscheiden.");
                continue;
            }

            result.Prefixes.Add(source.Prefix);
            foreach (var group in source.Sets.Keys)
            {
                var number = Table.Value.FindIndex(item => item.Name.Equals(group, StringComparison.OrdinalIgnoreCase));
                if (number < 0 || found.Count == MostSets)
                {
                    skipped(source.Mod, number < 0 ? $"Die Gruppe „{group}“ gibt es nicht." : "Mehr Gruppen kann Skyrim nicht unterscheiden.");
                    continue;
                }

                found.Add((result.Prefixes.Count - 1, number, source));
            }
        }

        var next = Enumerable.Repeat(1, Groups.Count).ToArray();
        foreach (var (mod, group, source) in found.OrderBy(item => item.Group).ThenBy(item => item.Mod))
        {
            var count = source.Sets.First(item => item.Key.Equals(Groups[group], StringComparison.OrdinalIgnoreCase)).Value;
            result.Sets.Add(new AlternateSet(mod, group, next[group], count, source));
            next[group] += count;
        }

        result.Checksum = (int)(MotionSets.Checksum(string.Join('|', result.Sets.Select(set => $"{set.Source.Prefix},{set.Group},{set.Base},{set.Count}"))) & int.MaxValue);
        return result;
    }

    /// <summary>Baut die Auswahlpunkte in eine Verhaltensdatei ein.</summary>
    /// <param name="exists">Sagt, ob es eine Bewegung gibt, vom Ordner der Figur aus gesehen.</param>
    /// <returns>Null, wenn die Datei keine der Bewegungen abspielt, sonst der neue Inhalt mit allen eingebauten Bewegungen.</returns>
    /// <exception cref="InvalidDataException">Die Datei ist beschädigt oder zu stark verändert.</exception>
    public (byte[] Content, List<string> Files)? Apply(byte[] content, Func<string, bool> exists, bool isRoot)
    {
        var groups = Sets.GroupBy(set => set.Group).ToDictionary(group => group.Key, group => group.ToList());
        var clips = new List<(string File, int Group, List<(string File, float[] Times, string[] Events)?> Others)>();
        foreach (var file in HavokPackfile.ReadAll(content).Objects.Where(item => item.Type.Name == "hkbClipGenerator").Select(ClipFile).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (file.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) && GroupOf.Value.TryGetValue(Path.ChangeExtension(file[Prefix.Length..], null), out var group) && groups.TryGetValue(group, out var sets))
            {
                var others = sets.SelectMany(set => Enumerable.Range(0, set.Count).Select(number => Other(set.Source, number, file))).ToList();
                if (others.Any(other => other is not null))
                {
                    clips.Add((file, group, others));
                }
            }
        }

        // Skripte setzen die Variablen an der obersten Datei der Figur, von dort gelangen sie in die anderen.
        var needed = isRoot ? groups.Keys : clips.Select(clip => clip.Group).Distinct();
        var variables = needed.Order().Select(group => Variable + Groups[group]).SelectMany(name => new[] { name, name + "_crc" }).ToList();
        if (variables.Count == 0)
        {
            return null;
        }

        var image = new HavokImage(content);
        FnisPatch.AddVariables(image, [.. variables.Append(Variable + "_crc").Select(name => new FnisVariable(name, 3, 0))]);
        BehaviorPatch.AddEvents(image, clips.SelectMany(clip => clip.Others).SelectMany(other => other?.Events ?? []));
        var (root, objects) = HavokPackfile.ReadAll(image.Write());
        var texts = objects.Single(item => item.Type.Name == "hkbBehaviorGraphStringData");
        var (names, events) = (Names(texts, "variableNames"), Names(texts, "eventNames"));

        var points = new Dictionary<HavokObject, HavokObject>();
        foreach (var clip in objects.Where(item => item.Type.Name == "hkbClipGenerator"))
        {
            var file = ClipFile(clip);
            if (clips.Find(item => item.File.Equals(file, StringComparison.OrdinalIgnoreCase)) is { File: not null } found)
            {
                points.Add(clip, Point(clip, names[Variable + Groups[found.Group]], found.Others, events));
            }
        }

        foreach (var item in objects)
        {
            Redirect(item, points);
        }

        return (HavokPackfile.Write(root), clips.SelectMany(clip => clip.Others).OfType<(string File, float[], string[])>().Select(other => other.File).Distinct(StringComparer.OrdinalIgnoreCase).ToList());

        (string, float[], string[])? Other(FnisAlternatives source, int number, string file)
        {
            var name = $"{source.Prefix}{number}_{file[(file.LastIndexOf('\\') + 1)..]}";
            var path = $"{Prefix}{source.Mod}\\{name}";
            var triggers = source.Triggers.GetValueOrDefault(name) ?? [];
            return exists(path) ? (path, [.. triggers.Select(trigger => trigger.Time)], [.. triggers.Select(trigger => trigger.Event)]) : null;
        }
    }

    private static string ClipFile(HavokObject clip) => clip["animationName"] is byte[] text ? Encoding.UTF8.GetString(text) : "";

    private static Dictionary<string, int> Names(HavokObject texts, string member)
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (index, name) in ((object?[]?)texts[member] ?? []).Index())
        {
            result.TryAdd(name is byte[] text ? Encoding.UTF8.GetString(text) : "", index);
        }

        return result;
    }

    private static HavokObject Point(HavokObject clip, int variable, List<(string File, float[] Times, string[] Events)?> others, Dictionary<string, int> events)
    {
        var binding = new HavokObject(HavokClasses.All["hkbVariableBindingSet"]);
        var entry = new HavokObject(binding.Type.Members.Single(member => member.Name == "bindings").Struct!)
        {
            ["memberPath"] = PatchText.Bytes("selectedGeneratorIndex"),
            ["variableIndex"] = BitConverter.GetBytes(variable),
            ["bitIndex"] = new byte[] { 0xFF },
        };
        binding["bindings"] = new object?[] { entry };
        binding["indexOfBindingToEnable"] = BitConverter.GetBytes(-1);

        var point = new HavokObject(HavokClasses.All["hkbManualSelectorGenerator"]);
        point["variableBindingSet"] = binding;
        point["name"] = (byte[])[.. clip["name"] as byte[] ?? [], .. "_FNISaa"u8];
        // Fehlt ein Ersatz, spielt an seiner Stelle Skyrims eigene Bewegung.
        point["generators"] = (object?[])[clip, .. others.Select(other => other is { } known ? Copy(clip, known) : clip)];
        return point;

        HavokObject Copy(HavokObject source, (string File, float[] Times, string[] Events) other)
        {
            var copy = new HavokObject(source.Type);
            source.Values.CopyTo(copy.Values, 0);
            copy["animationName"] = PatchText.Bytes(other.File);
            if (other.Events.Length > 0)
            {
                var triggers = new HavokObject(HavokClasses.All["hkbClipTriggerArray"]);
                var list = triggers.Type.Members.Single(member => member.Name == "triggers").Struct!;
                triggers["triggers"] = other.Times.Zip(other.Events, object? (time, name) =>
                {
                    var trigger = new HavokObject(list) { ["localTime"] = BitConverter.GetBytes(time), ["relativeToEndOfClip"] = new[] { float.IsNegative(time) ? (byte)1 : (byte)0 } };
                    trigger["event"] = new HavokObject(list.Members.Single(member => member.Name == "event").Struct!) { ["id"] = BitConverter.GetBytes(events[name]) };
                    return trigger;
                }).ToArray();
                copy["triggers"] = triggers;
            }

            return copy;
        }
    }

    // Alles, was bisher auf die Bewegung zeigte, zeigt nun auf den Auswahlpunkt.
    private static void Redirect(HavokObject item, Dictionary<HavokObject, HavokObject> points)
    {
        // Bewegungen zu zweit laufen abgestimmt und brauchen ihre Bewegung direkt.
        if (item.Type.Name == "BSSynchronizedClipGenerator")
        {
            return;
        }

        for (var index = 0; index < item.Values.Length; index++)
        {
            if (item.Type.Members[index].Kind == HavokKind.Reference)
            {
                if (item.Values[index] is object?[] list)
                {
                    for (var at = 0; at < list.Length; at++)
                    {
                        list[at] = list[at] is HavokObject clip && points.TryGetValue(clip, out var point) ? point : list[at];
                    }
                }
                else if (item.Values[index] is HavokObject clip && points.TryGetValue(clip, out var point))
                {
                    item.Values[index] = point;
                }
            }
            else
            {
                foreach (var part in item.Values[index] is object?[] parts ? parts : [item.Values[index]])
                {
                    if (part is HavokObject inner)
                    {
                        Redirect(inner, points);
                    }
                }
            }
        }
    }
}
