using System.Xml;
using System.Xml.Linq;

namespace NordCore.Core;

public enum FomodGroupType
{
    SelectAny,
    SelectAll,
    SelectExactlyOne,
    SelectAtMostOne,
    SelectAtLeastOne,
}

public enum FomodOptionType
{
    Optional,
    Recommended,
    Required,
    CouldBeUsable,
    NotUsable,
}

public enum FomodFileState
{
    Missing,
    Inactive,
    Active,
}

/// <summary>Eine Auswahlmöglichkeit. ImageFile ist ein Bild auf der Festplatte oder null.</summary>
public sealed class FomodOption
{
    public required string Name { get; init; }

    public required string Description { get; init; }

    public string? ImageFile { get; init; }

    internal List<FomodFile> Files { get; init; } = [];

    internal List<(string Name, string Value)> Flags { get; init; } = [];

    internal Func<FomodContext, FomodOptionType> Type { get; init; } = _ => FomodOptionType.Optional;
}

public sealed record FomodGroup(string Name, FomodGroupType Type, IReadOnlyList<FomodOption> Options)
{
    public bool IsExclusive => Type is FomodGroupType.SelectExactlyOne or FomodGroupType.SelectAtMostOne;
}

public sealed class FomodStep
{
    public required string Name { get; init; }

    public required IReadOnlyList<FomodGroup> Groups { get; init; }

    internal Func<FomodContext, bool> Visible { get; init; } = _ => true;
}

internal sealed record FomodFile(string Source, string Target, bool IsFolder, int Priority, bool Always, bool IfUsable);

internal sealed record FomodContext(Dictionary<string, string> Flags, Func<string, FomodFileState> FileState, Version? Game);

/// <summary>
/// Der Auswahl-Installer einer Mod (fomod/ModuleConfig.xml). Er arbeitet auf dem entpackten Archiv,
/// merkt sich die Auswahl und berechnet daraus die Dateien. Er führt nichts aus.
/// </summary>
public sealed class FomodInstaller
{
    private readonly string _folder;
    private readonly List<string> _files;
    private readonly string _root;
    private readonly Func<string, FomodFileState> _fileState;
    private readonly Version? _game;
    private readonly List<FomodStep> _steps;
    private readonly List<FomodFile> _required;
    private readonly List<(Func<FomodContext, bool> Condition, List<FomodFile> Files)> _conditional;
    private readonly HashSet<FomodOption> _selected = [];
    private readonly HashSet<FomodStep> _entered = [];
    private readonly List<string> _previous = [];

    private FomodInstaller(string folder, Func<string, FomodFileState> fileState, Version? game)
    {
        _folder = folder;
        _fileState = fileState;
        _game = game;
        _files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/')).ToList();
        var config = _files.Where(IsConfig).MinBy(file => file.Length)
            ?? throw new InvalidDataException("Der Installer dieser Mod fehlt.");
        _root = config[..^"fomod/ModuleConfig.xml".Length];

        XElement xml;
        try
        {
            xml = LoadXml(File.ReadAllBytes(PathOf(config)));
        }
        catch (XmlException e)
        {
            throw new InvalidDataException("Der Installer dieser Mod ist beschädigt.", e);
        }

        Name = Child(xml, "moduleName")?.Value.Trim();
        ImageFile = FindImage(Child(xml, "moduleImage"));
        _required = ReadFiles(Child(xml, "requiredInstallFiles"));
        _steps = Ordered(Child(xml, "installSteps"), "installStep").Select(ReadStep).ToList();
        _conditional = Children(Child(Child(xml, "conditionalFileInstalls"), "patterns"), "pattern")
            .Select(pattern => (ReadCondition(Child(pattern, "dependencies")), ReadFiles(Child(pattern, "files")))).ToList();
        if (Child(xml, "moduleDependencies") is { } needed && !ReadCondition(needed)(ContextAt(null)))
        {
            var missing = needed.Descendants().Where(element => element.Name.LocalName.Equals("fileDependency", StringComparison.OrdinalIgnoreCase)
                && !ReadSingleCondition(element)(ContextAt(null))).Select(element => element.Attribute("file")?.Value).Distinct().ToList();
            throw new InvalidDataException(missing.Count == 0
                ? "Diese Mod setzt eine andere Spielversion voraus."
                : $"Diese Mod setzt andere Mods voraus, die hier nicht aktiv sind: {string.Join(", ", missing)}");
        }
    }

    public string? Name { get; }

    /// <summary>Titelbild der Mod oder null.</summary>
    public string? ImageFile { get; }

    /// <summary>Hängt von der Auswahl ab: Spätere Seiten können dadurch erscheinen oder verschwinden.</summary>
    public IReadOnlyList<FomodStep> VisibleSteps => Walk().Select(item => item.Step).ToList();

    public static bool IsConfig(string path) =>
        $"/{path}".EndsWith("/fomod/ModuleConfig.xml", StringComparison.OrdinalIgnoreCase);

    /// <param name="fileState">Zustand einer Datei unter Data im aktiven Profil.</param>
    /// <exception cref="InvalidDataException">Der Installer ist beschädigt oder seine Voraussetzungen fehlen.</exception>
    public static FomodInstaller Load(string folder, Func<string, FomodFileState> fileState, Version? game) => new(folder, fileState, game);

    public bool IsSelected(FomodOption option) => _selected.Contains(option);

    public FomodOptionType TypeOf(FomodOption option) =>
        option.Type(ContextAt(_steps.First(step => step.Groups.Any(group => group.Options.Contains(option)))));

    /// <summary>Übernimmt die Auswahl einer früheren Installation als Vorgabe, wie sie in Choices steht.</summary>
    public void Preselect(IEnumerable<string> choices) => _previous.AddRange(choices);

    // Liefert null, wenn es für diese Gruppe keine frühere Auswahl gibt oder sie nicht mehr passt.
    private List<FomodOption>? TakePrevious(FomodGroup group)
    {
        foreach (var line in _previous.Where(line => line.StartsWith($"{group.Name}: ", StringComparison.Ordinal)))
        {
            var rest = line[(group.Name.Length + 2)..] + ", ";
            var options = new List<FomodOption>();
            foreach (var option in group.Options.Where(option => option.Name.Length > 0))
            {
                if (rest.StartsWith(option.Name + ", ", StringComparison.Ordinal))
                {
                    options.Add(option);
                    rest = rest[(option.Name.Length + 2)..];
                }
            }

            if (rest.Length == 0)
            {
                // Gruppen verschiedener Seiten können gleich heißen, jede Zeile gilt nur einmal.
                _previous.Remove(line);
                return options;
            }
        }

        return null;
    }

    /// <summary>Beim ersten Betreten gelten die Empfehlungen der Mod, später bleibt die eigene Auswahl erhalten.</summary>
    public void Enter(FomodStep step)
    {
        var first = _entered.Add(step);
        foreach (var group in step.Groups)
        {
            var previous = first ? TakePrevious(group) : null;
            previous?.ForEach(option => Add(group, option));
            foreach (var option in group.Options)
            {
                var type = TypeOf(option);
                if (type == FomodOptionType.NotUsable)
                {
                    _selected.Remove(option);
                }
                else if (type == FomodOptionType.Required || group.Type == FomodGroupType.SelectAll
                    || (first && previous is null && type == FomodOptionType.Recommended && !(group.IsExclusive && group.Options.Any(IsSelected))))
                {
                    Add(group, option);
                }
            }

            if (first && group.Type is FomodGroupType.SelectExactlyOne or FomodGroupType.SelectAtLeastOne && !group.Options.Any(IsSelected)
                && group.Options.FirstOrDefault(option => TypeOf(option) != FomodOptionType.NotUsable) is { } fallback)
            {
                Add(group, fallback);
            }
        }
    }

    public bool CanToggle(FomodGroup group, FomodOption option) =>
        group.Type != FomodGroupType.SelectAll && TypeOf(option) is not (FomodOptionType.Required or FomodOptionType.NotUsable);

    public void Toggle(FomodGroup group, FomodOption option)
    {
        if (!CanToggle(group, option))
        {
            return;
        }

        if (!IsSelected(option))
        {
            Add(group, option);
        }
        else if (group.Type != FomodGroupType.SelectExactlyOne)
        {
            _selected.Remove(option);
        }
    }

    /// <summary>Nennt, was auf dieser Seite noch fehlt, sonst null.</summary>
    public string? Check(FomodStep step)
    {
        foreach (var group in step.Groups)
        {
            var count = group.Options.Count(IsSelected);
            if (count == 0 && group.Type is FomodGroupType.SelectExactlyOne or FomodGroupType.SelectAtLeastOne
                && group.Options.Any(option => TypeOf(option) != FomodOptionType.NotUsable))
            {
                return $"Wähle bei „{group.Name}“ noch etwas aus.";
            }

            if (count > 1 && group.IsExclusive)
            {
                return $"Wähle bei „{group.Name}“ nur eines aus.";
            }
        }

        return null;
    }

    /// <summary>Berechnet die Dateien der getroffenen Auswahl. Source ist der Pfad im entpackten Archiv.</summary>
    /// <exception cref="InvalidDataException">Die Auswahl enthält nichts oder einen unzulässigen Pfad.</exception>
    public ModAnalysis Resolve(ModAnalysis basis)
    {
        var walk = Walk().ToList();
        var final = ContextAt(null);
        var chosen = new List<FomodFile>(_required);
        foreach (var option in walk.SelectMany(item => item.Step.Groups).SelectMany(group => group.Options))
        {
            chosen.AddRange(IsSelected(option)
                ? option.Files
                : option.Files.Where(file => file.Always || (file.IfUsable && TypeOf(option) != FomodOptionType.NotUsable)));
        }

        chosen.AddRange(_conditional.Where(item => item.Condition(final)).SelectMany(item => item.Files));

        // Höhere Priorität gewinnt, bei gleicher die spätere Angabe.
        var wanted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var skipped = new List<string>();
        foreach (var file in chosen.OrderBy(file => file.Priority))
        {
            var found = false;
            foreach (var (source, target) in Expand(file))
            {
                found = true;
                var path = SafePath.Normalize(target);
                if (path.StartsWith("data/", StringComparison.OrdinalIgnoreCase))
                {
                    path = path["data/".Length..];
                }

                wanted[path] = source;
            }

            if (!found)
            {
                // Kommt oft vor: Viele Installer verweisen für "nichts tun" auf einen leeren Ordner.
                Log.Write($"Installer nennt etwas, das im Archiv fehlt oder leer ist: {file.Source}");
            }
        }

        var relocate = Enb.RelocatePreset(wanted.Keys);
        foreach (var (path, source) in wanted)
        {
            var target = relocate(path) ?? (ModAnalysis.IsAllowed(path) ? path : "");
            if (target.Length > 0)
            {
                targets[target] = source;
            }
            else
            {
                skipped.Add(source);
            }
        }

        if (targets.Count == 0)
        {
            throw new InvalidDataException("Diese Auswahl enthält keine Dateien.");
        }

        var files = targets.Select(pair => new ModFile(pair.Value, pair.Key, new FileInfo(PathOf(pair.Value)).Length)).ToList();
        var choices = walk.SelectMany(item => item.Step.Groups)
            .Select(group => (group.Name, Options: group.Options.Where(IsSelected).Select(option => option.Name).ToList()))
            .Where(group => group.Options.Count > 0).Select(group => $"{group.Name}: {string.Join(", ", group.Options)}").ToList();
        var info = ModAnalysis.ReadInfo(_files.Find(file => file.Equals($"{_root}fomod/info.xml", StringComparison.OrdinalIgnoreCase)) is { } details
            ? File.ReadAllBytes(PathOf(details)) : null);
        return basis with
        {
            Name = info.Name ?? (Name is { Length: > 0 } ? Name : basis.Name),
            Version = info.Version ?? basis.Version,
            Author = info.Author,
            Files = files,
            Skipped = skipped.Distinct().ToList(),
            Choices = choices,
        };
    }

    private void Add(FomodGroup group, FomodOption option)
    {
        if (group.IsExclusive)
        {
            _selected.ExceptWith(group.Options);
        }

        _selected.Add(option);
    }

    // Geht die Seiten der Reihe nach durch: Jede Auswahl setzt Merker, von denen spätere Seiten abhängen.
    private IEnumerable<(FomodStep Step, FomodContext Context)> Walk()
    {
        var context = new FomodContext(new(StringComparer.OrdinalIgnoreCase), _fileState, _game);
        foreach (var step in _steps.Where(step => step.Visible(context)))
        {
            foreach (var (name, value) in step.Groups.SelectMany(group => group.Options).Where(IsSelected).SelectMany(option => option.Flags))
            {
                context.Flags[name] = value;
            }

            yield return (step, context);
        }
    }

    // Merker bis einschließlich dieser Seite, ohne Angabe die aller Seiten.
    private FomodContext ContextAt(FomodStep? step)
    {
        var context = new FomodContext(new(StringComparer.OrdinalIgnoreCase), _fileState, _game);
        foreach (var (current, state) in Walk())
        {
            context = state;
            if (current == step)
            {
                break;
            }
        }

        return context;
    }

    private IEnumerable<(string Source, string Target)> Expand(FomodFile file)
    {
        var source = (_root + file.Source).Trim('/');
        if (!file.IsFolder)
        {
            return _files.Where(path => path.Equals(source, StringComparison.OrdinalIgnoreCase)).Select(path => (path, file.Target));
        }

        var prefix = source.Length == 0 ? "" : source + "/";
        return _files.Where(path => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(path => (path, $"{file.Target}/{path[prefix.Length..]}".TrimStart('/')));
    }

    private FomodStep ReadStep(XElement step) => new()
    {
        Name = step.Attribute("name")?.Value.Trim() ?? "",
        Visible = Child(step, "visible") is { } visible ? ReadCondition(Child(visible, "dependencies") ?? visible) : _ => true,
        Groups = Ordered(Child(step, "optionalFileGroups"), "group").Select(group => new FomodGroup(
            group.Attribute("name")?.Value.Trim() ?? "",
            Enum.TryParse<FomodGroupType>(group.Attribute("type")?.Value, true, out var type) ? type : FomodGroupType.SelectAny,
            Ordered(Child(group, "plugins"), "plugin").Select(ReadOption).ToList())).ToList(),
    };

    private FomodOption ReadOption(XElement option) => new()
    {
        Name = option.Attribute("name")?.Value.Trim() ?? "",
        Description = Child(option, "description")?.Value.Trim() ?? "",
        ImageFile = FindImage(Child(option, "image")),
        Files = ReadFiles(Child(option, "files")),
        Flags = Children(Child(option, "conditionFlags"), "flag")
            .Select(flag => (flag.Attribute("name")?.Value ?? "", flag.Value.Trim())).ToList(),
        Type = ReadType(Child(option, "typeDescriptor")),
    };

    private static Func<FomodContext, FomodOptionType> ReadType(XElement? descriptor)
    {
        static FomodOptionType Parse(XElement? type) =>
            Enum.TryParse<FomodOptionType>(type?.Attribute("name")?.Value, true, out var value) ? value : FomodOptionType.Optional;

        if (Child(descriptor, "dependencyType") is not { } dependent)
        {
            var type = Parse(Child(descriptor, "type"));
            return _ => type;
        }

        var fallback = Parse(Child(dependent, "defaultType"));
        var patterns = Children(Child(dependent, "patterns"), "pattern")
            .Select(pattern => (Condition: ReadCondition(Child(pattern, "dependencies")), Type: Parse(Child(pattern, "type")))).ToList();
        return context => patterns.Where(pattern => pattern.Condition(context)).Select(pattern => pattern.Type)
            .FirstOrDefault(fallback);
    }

    private static Func<FomodContext, bool> ReadCondition(XElement? dependencies)
    {
        var conditions = (dependencies?.Elements() ?? []).Select(ReadSingleCondition).ToList();
        return dependencies?.Attribute("operator")?.Value.Equals("Or", StringComparison.OrdinalIgnoreCase) == true
            ? context => conditions.Count == 0 || conditions.Any(condition => condition(context))
            : context => conditions.All(condition => condition(context));
    }

    private static Func<FomodContext, bool> ReadSingleCondition(XElement element)
    {
        string Value(string name) => element.Attribute(name)?.Value ?? "";
        switch (element.Name.LocalName.ToLowerInvariant())
        {
            case "dependencies":
                return ReadCondition(element);
            case "flagdependency":
                var (flag, expected) = (Value("flag"), Value("value").Trim());
                return context => context.Flags.GetValueOrDefault(flag, "").Equals(expected, StringComparison.OrdinalIgnoreCase);
            case "filedependency":
                var file = Value("file").Replace('\\', '/').TrimStart('/');
                return Enum.TryParse<FomodFileState>(Value("state"), true, out var state)
                    ? context => context.FileState(file) == state
                    : _ => true;
            case "gamedependency" when Version.TryParse(Value("version"), out var needed):
                return context => context.Game is null || context.Game >= needed;
            default:
                // Etwa fommDependency: verlangt eine Version eines anderen Modmanagers.
                return _ => true;
        }
    }

    private static List<FomodFile> ReadFiles(XElement? files) => (files?.Elements() ?? []).Select(element =>
    {
        bool Flag(string name) => element.Attribute(name)?.Value.Trim().ToLowerInvariant() is "true" or "1";
        var source = Clean(element.Attribute("source")?.Value ?? "");
        var raw = element.Attribute("destination")?.Value;
        var isFolder = element.Name.LocalName.Equals("folder", StringComparison.OrdinalIgnoreCase);
        var target = raw is null ? source : Clean(raw);
        if (!isFolder && raw is not null && (target.Length == 0 || raw.EndsWith('/') || raw.EndsWith('\\')))
        {
            target = $"{target}/{source[(source.LastIndexOf('/') + 1)..]}".TrimStart('/');
        }

        return new FomodFile(
            source, target, isFolder, int.TryParse(element.Attribute("priority")?.Value, out var priority) ? priority : 0,
            Flag("alwaysInstall"), Flag("installIfUsable"));
    }).ToList();

    private static string Clean(string path) => path.Replace('\\', '/').Trim('/');

    private string? FindImage(XElement? image) =>
        image?.Attribute("path")?.Value is { Length: > 0 } path
        && _files.Find(file => file.Equals(_root + Clean(path), StringComparison.OrdinalIgnoreCase)) is { } found
            ? PathOf(found) : null;

    private string PathOf(string file) => Path.Combine(_folder, file.Replace('/', '\\'));

    private static XElement? Child(XElement? parent, string name) => Children(parent, name).FirstOrDefault();

    private static IEnumerable<XElement> Children(XElement? parent, string name) =>
        parent?.Elements().Where(element => element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? [];

    // Ohne Angabe schreibt das Format alphabetische Reihenfolge vor.
    private static IEnumerable<XElement> Ordered(XElement? parent, string name)
    {
        static string NameOf(XElement element) => element.Attribute("name")?.Value ?? "";
        return parent?.Attribute("order")?.Value.ToLowerInvariant() switch
        {
            "explicit" => Children(parent, name),
            "descending" => Children(parent, name).OrderByDescending(NameOf, StringComparer.OrdinalIgnoreCase),
            _ => Children(parent, name).OrderBy(NameOf, StringComparer.OrdinalIgnoreCase),
        };
    }

    /// <exception cref="XmlException">Kein lesbares XML.</exception>
    internal static XElement LoadXml(byte[] content)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit };
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(content), settings);
            return XDocument.Load(reader).Root!;
        }
        catch (XmlException)
        {
            // Manche Dateien nennen eine andere Kodierung, als sie benutzen. Als Text gelesen zählt die Angabe nicht.
            using var text = new StreamReader(new MemoryStream(content), detectEncodingFromByteOrderMarks: true);
            using var reader = XmlReader.Create(new StringReader(text.ReadToEnd().TrimStart()), settings);
            return XDocument.Load(reader).Root!;
        }
    }
}
