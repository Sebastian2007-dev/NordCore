namespace NordCore.Core;

internal enum HavokKind
{
    /// <summary>Verwaltungsdaten von hkReferencedObject: ein Zeiger und vier Byte, immer null.</summary>
    Header,
    Value,
    Text,
    Reference,
    Struct,
}

/// <param name="Size">Größe eines Werts in Byte, nur bei Value.</param>
/// <param name="Align">Ausrichtung eines Werts, nur bei Value.</param>
internal sealed record HavokMember(string Name, HavokKind Kind, bool IsArray = false, int Size = 0, int Align = 0, HavokClass? Struct = null);

/// <summary>Eine Havok-Klasse der Fassung hk_2010.2.0-r1, wie sie in alten und neuen Skyrim-Dateien vorkommt.</summary>
internal sealed record HavokClass(string Name, uint Signature, params HavokMember[] Members)
{
    public (int Size, int Align) SizeWith(int pointer)
    {
        var (size, align) = (0, 1);
        foreach (var member in Members)
        {
            var (memberSize, memberAlign) = SizeOf(member, pointer);
            size = Round(size, memberAlign) + memberSize;
            align = Math.Max(align, memberAlign);
        }

        return (Round(size, align), align);
    }

    public static (int Size, int Align) SizeOf(HavokMember member, int pointer) => member switch
    {
        { IsArray: true } => (pointer + 8, pointer),
        { Kind: HavokKind.Header } => (pointer * 2, pointer),
        { Kind: HavokKind.Value } => (member.Size, member.Align),
        { Kind: HavokKind.Struct } => member.Struct!.SizeWith(pointer),
        _ => (pointer, pointer),
    };

    public static int Round(int value, int align) => (value + align - 1) / align * align;
}

/// <summary>Die Klassen, aus denen Animationen und Skelette bestehen. Verhaltensdateien brauchen viele weitere.</summary>
internal static class HavokClasses
{
    private static readonly HavokMember Header = new("", HavokKind.Header);

    private static readonly HavokClass NamedVariant = new("hkRootLevelContainerNamedVariant", 0,
        Text("name"), Text("className"), Reference("variant"));

    private static readonly HavokClass Annotation = new("hkaAnnotationTrackAnnotation", 0, Value("time", 4), Text("text"));

    private static readonly HavokClass AnnotationTrack = new("hkaAnnotationTrack", 0, Text("trackName"), Structs("annotations", Annotation));

    private static readonly HavokClass Bone = new("hkaBone", 0, Text("name"), Value("lockTranslation", 1));

    private static readonly HavokClass LocalFrame = new("hkaSkeletonLocalFrameOnBone", 0, Reference("localFrame"), Value("boneIndex", 4));

    private static readonly HavokMember[] Animation =
    [
        Header, Value("type", 4), Value("duration", 4), Value("numberOfTransformTracks", 4), Value("numberOfFloatTracks", 4),
        Reference("extractedMotion"), Structs("annotationTracks", AnnotationTrack),
    ];

    // Diese vier nennt jede Datei, auch wenn sie nicht vorkommen.
    public static (string Name, uint Signature)[] Always { get; } =
        [("hkClass", 0x75585EF6), ("hkClassMember", 0x5C7EA4C2), ("hkClassEnum", 0x8A3609CF), ("hkClassEnumItem", 0xCE6F8A6C)];

    public static IReadOnlyDictionary<string, HavokClass> All { get; } = new HavokClass[]
    {
        new("hkRootLevelContainer", 0x2772C11E, Structs("namedVariants", NamedVariant)),
        new("hkMemoryResourceContainer", 0x4762F92A, Header, Text("name"), Reference("parent"), References("resourceHandles"), References("children")),
        new("hkaAnimationContainer", 0x8DC20333, Header, References("skeletons"), References("animations"), References("bindings"),
            References("attachments"), References("skins")),
        new("hkaAnimationBinding", 0x66EAC971, Header, Text("originalSkeletonName"), Reference("animation"),
            Values("transformTrackToBoneIndices", 2), Values("floatTrackToFloatSlotIndices", 2), Value("blendHint", 1)),
        new("hkaSplineCompressedAnimation", 0x792EE0BB,
        [
            .. Animation, Value("numFrames", 4), Value("numBlocks", 4), Value("maxFramesPerBlock", 4), Value("maskAndQuantizationSize", 4),
            Value("blockDuration", 4), Value("blockInverseDuration", 4), Value("frameDuration", 4), Values("blockOffsets", 4),
            Values("floatBlockOffsets", 4), Values("transformOffsets", 4), Values("floatOffsets", 4), Values("data", 1), Value("endian", 4),
        ]),
        new("hkaInterleavedUncompressedAnimation", 0x930AF031, [.. Animation, Values("transforms", 48), Values("floats", 4)]),
        new("hkaDefaultAnimatedReferenceFrame", 0x6D85E445, Header, Value("up", 16), Value("forward", 16), Value("duration", 4),
            Values("referenceFrameSamples", 16)),
        new("hkaSkeleton", 0x366E8220, Header, Text("name"), Values("parentIndices", 2), Structs("bones", Bone), Values("referencePose", 48),
            Values("referenceFloats", 4), Texts("floatSlots"), Structs("localFrames", LocalFrame)),
    }.ToDictionary(item => item.Name);

    private static HavokMember Text(string name) => new(name, HavokKind.Text);

    private static HavokMember Texts(string name) => new(name, HavokKind.Text, true);

    private static HavokMember Reference(string name) => new(name, HavokKind.Reference);

    private static HavokMember References(string name) => new(name, HavokKind.Reference, true);

    private static HavokMember Value(string name, int size) => new(name, HavokKind.Value, false, size, size);

    private static HavokMember Values(string name, int size) => new(name, HavokKind.Value, true, size, Math.Min(size, 16));

    private static HavokMember Structs(string name, HavokClass type) => new(name, HavokKind.Struct, true, Struct: type);
}
