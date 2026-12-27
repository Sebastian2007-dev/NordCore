using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace NordCore.Core;

/// <summary>Eine wählbare Körperform. Groups nennt, für welche Körper und Kleidung sie gemacht ist.</summary>
public sealed record BodyPreset(string Name, IReadOnlyList<string> Groups);

/// <summary>Mehrere Vorlagen erzeugen dieselbe Datei, nur eine kann ins Spiel. Output ist deren Pfad ohne Endung.</summary>
public sealed record BodyVariant(string Output, IReadOnlyList<string> Outfits);

/// <summary>
/// Die Wahl eines Profils. Variants ordnet einem Output die gewünschte Vorlage zu. Physics bevorzugt überall
/// Vorlagen, die sich bewegen. Dafür braucht das Spiel weitere Mods.
/// </summary>
public sealed record BodyChoice(string Preset, Dictionary<string, string> Variants, bool Physics = false);

/// <summary>Alle Körperformen und Vorlagen für BodySlide aus den aktiven Mods.</summary>
public sealed class BodyCatalog
{
    internal const string Folder = "calientetools/bodyslide/";
    // Viele Vorlagen gibt es doppelt, ihr Name nennt die Physik. "(No HDT)" ist die ohne.
    private static readonly Regex PhysicsName = new(@"(?<!\bno )\b(physics|hdt|smp|cbpc)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private const string PresetFolder = Folder + "sliderpresets/";
    private const string TemplateFolder = Folder + "slidersets/";

    private readonly Dictionary<string, HashSet<string>> _groups = new(StringComparer.Ordinal);
    private readonly List<(string Name, string Output, int Place)> _outfits = [];
    private readonly HashSet<string> _models;

    private BodyCatalog(IEnumerable<string> targets)
    {
        _models = targets.Where(IsModel).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<BodyPreset> Presets { get; private set; } = [];

    internal static bool HasPresets(IEnumerable<string> targets) =>
        targets.Any(target => target.StartsWith(PresetFolder, StringComparison.OrdinalIgnoreCase));

    /// <summary>Vorlagen, aus denen BodySlide Modelle baut. Oft fehlen die fertigen Modelle in der Mod.</summary>
    internal static bool HasTemplates(IEnumerable<string> targets) =>
        targets.Any(target => target.StartsWith(TemplateFolder, StringComparison.OrdinalIgnoreCase));

    internal static bool IsModel(string target) => target.EndsWith(".nif", StringComparison.OrdinalIgnoreCase);

    internal static BodyCatalog Read(IReadOnlyCollection<DeployFile> files)
    {
        var catalog = new BodyCatalog(files.Select(file => file.Target));
        var presets = new Dictionary<string, BodyPreset>(StringComparer.Ordinal);
        var places = files.Select(file => file.ModId).Distinct().Index().ToDictionary(mod => mod.Item, mod => mod.Index);
        foreach (var file in files.Where(file => file.Target.StartsWith(Folder, StringComparison.OrdinalIgnoreCase)))
        {
            var folder = file.Target[Folder.Length..].Split('/')[0].ToLowerInvariant();
            var type = Path.GetExtension(file.Target).ToLowerInvariant();
            if ((folder, type) is not (("sliderpresets" or "slidergroups", ".xml") or ("slidersets", ".osp" or ".xml")) || Load(file) is not { } xml)
            {
                continue;
            }

            switch (folder)
            {
                case "sliderpresets":
                    foreach (var preset in xml.Elements("Preset"))
                    {
                        var name = NameOf(preset);
                        var groups = preset.Elements("Group").Select(NameOf).Where(group => group.Length > 0).Distinct().ToList();
                        if (name.Length > 0 && !name.Contains('"') && groups.Count > 0)
                        {
                            presets.TryAdd(name, new BodyPreset(name, groups));
                        }
                    }

                    break;
                case "slidergroups":
                    foreach (var group in xml.Elements("Group"))
                    {
                        if (!catalog._groups.TryGetValue(NameOf(group), out var members))
                        {
                            catalog._groups[NameOf(group)] = members = new(StringComparer.Ordinal);
                        }

                        members.UnionWith(group.Elements("Member").Select(NameOf));
                    }

                    break;
                default:
                    catalog._outfits.AddRange(xml.Elements("SliderSet").Where(catalog.HasSource).Select(set => (
                        NameOf(set), OutputOf(set), places[file.ModId])));
                    break;
            }
        }

        catalog.Presets = presets.Values.OrderBy(preset => preset.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return catalog;
    }

    /// <summary>Wo die Wahl einer Vorlage nötig ist, wenn diese Form gebaut wird.</summary>
    public IReadOnlyList<BodyVariant> VariantsOf(BodyPreset preset, bool physics)
    {
        // Den Körper selbst zuerst, er ist die wichtigste Wahl.
        return OutputsOf(preset, physics).Where(variant => variant.Outfits.Count > 1)
            .OrderBy(variant => variant.Output.StartsWith(@"meshes\actors\character\", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ToList();
    }

    /// <summary>Gibt es Vorlagen wahlweise mit und ohne Physik?</summary>
    public bool HasPhysics(BodyPreset preset) => AllOutputsOf(preset)
        .Any(variant => variant.Outfits.Any(PhysicsName.IsMatch) && !variant.Outfits.All(PhysicsName.IsMatch));

    /// <summary>Je Ausgabedatei genau eine Vorlage: die gewählte, sonst die erste.</summary>
    internal IReadOnlyList<string> OutfitsOf(BodyPreset preset, BodyChoice choice) => OutputsOf(preset, choice.Physics)
        .Select(variant => choice.Variants.GetValueOrDefault(variant.Output) is { } wanted && variant.Outfits.Contains(wanted) ? wanted : variant.Outfits[0])
        .Distinct().ToList();

    // Je Mod gilt: Gibt es nur eine Fassung, bleibt sie unabhängig vom Wunsch. Sonst verlöre ein Körper wie 3BA,
    // der sich immer bewegt, gegen den einfacheren, auf dem er aufbaut.
    private IEnumerable<BodyVariant> OutputsOf(BodyPreset preset, bool physics) => AllOutputsOf(preset).Select(variant => variant with
    {
        Outfits = variant.Outfits.GroupBy(PlaceOf).SelectMany(mod =>
            mod.Where(name => PhysicsName.IsMatch(name) == physics).ToList() is { Count: > 0 } wanted ? wanted : mod.ToList()).ToList(),
    });

    // Bei gleichen Namen gilt die weiter unten stehende Mod.
    private int PlaceOf(string outfit) => _outfits.Where(item => item.Name == outfit).Max(item => item.Place);

    // Viele Mods vergessen, ihre Vorlagen einer Gruppe zuzuordnen. Fehlt das Modell sonst ganz, wäre der
    // Gegenstand im Spiel unsichtbar, deshalb werden auch solche Vorlagen gebaut.
    private IEnumerable<BodyVariant> AllOutputsOf(BodyPreset preset)
    {
        var members = preset.Groups.SelectMany(group => _groups.GetValueOrDefault(group) ?? []).ToHashSet(StringComparer.Ordinal);
        var grouped = _groups.Values.SelectMany(group => group).ToHashSet(StringComparer.Ordinal);
        foreach (var group in _outfits.GroupBy(outfit => outfit.Output, StringComparer.OrdinalIgnoreCase))
        {
            // Wie bei Dateien gewinnt die Mod, die weiter unten steht. Innerhalb einer Mod zählt deren Reihenfolge.
            var names = group.OrderByDescending(outfit => outfit.Place).Select(outfit => outfit.Name).Distinct().ToList();
            var outfits = names.Where(members.Contains).ToList();
            if (outfits.Count == 0 && !HasModel(group.Key))
            {
                outfits = names.Where(name => !grouped.Contains(name)).ToList();
            }

            if (outfits.Count > 0)
            {
                yield return new BodyVariant(group.Key, outfits);
            }
        }
    }

    private bool HasModel(string output) => new[] { "_1.nif", "_0.nif", ".nif" }.Any(end => _models.Contains(output.Replace('\\', '/') + end));

    // Manche Mods nennen Vorlagen, deren Dateien sie gar nicht enthalten.
    private bool HasSource(XElement set) => _models.Contains(
        $"{Folder}shapedata/{set.Element("DataFolder")?.Value.Trim()}/{set.Element("SourceFile")?.Value.Trim()}".Replace('\\', '/').Replace("//", "/"));

    // Manche Vorlagen trennen Ordner doppelt oder mit dem anderen Schrägstrich.
    private static string OutputOf(XElement set) => string.Join('\\',
        $"{set.Element("OutputPath")?.Value.Trim()}/{set.Element("OutputFile")?.Value.Trim()}".Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries));

    private static string NameOf(XElement element) => element.Attribute("name")?.Value ?? "";

    private static XElement? Load(DeployFile file)
    {
        try
        {
            return FomodInstaller.LoadXml(File.ReadAllBytes(file.Source));
        }
        catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException)
        {
            Log.Write($"BodySlide-Datei nicht lesbar, sie wird ausgelassen: {file.Target}: {e.Message}");
            return null;
        }
    }
}
