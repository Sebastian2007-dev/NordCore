namespace NordCore.Core;

/// <summary>Eine Mod in einer geteilten Liste. NexusMod und NexusFile fehlen, wenn die Herkunft unbekannt ist.</summary>
public sealed record SharedMod(string Name, string? Version, string ArchiveName, string ArchiveHash, int? NexusMod, int? NexusFile, List<string>? Choices)
{
    /// <summary>Dieselbe Mod in der eigenen Ablage: gleiches Archiv, sonst dieselbe Datei bei Nexus.</summary>
    public Mod? FindIn(IReadOnlyList<Mod> mods, Func<Mod, NexusSource?> sourceOf) =>
        mods.FirstOrDefault(mod => mod.ArchiveHash.Equals(ArchiveHash, StringComparison.OrdinalIgnoreCase))
        ?? (NexusMod is null ? null : mods.FirstOrDefault(mod => sourceOf(mod) is { } source && source.ModId == NexusMod
            && ((NexusFile is not null && source.FileId == NexusFile) || mod.ArchiveName.Equals(ArchiveName, StringComparison.OrdinalIgnoreCase))));

    public bool HasSameChoices(Mod mod) => (Choices ?? []).SequenceEqual(mod.Choices ?? []);
}

/// <summary>Mods eines Profils in ihrer Reihenfolge, zum Weitergeben an andere. Die Mods selbst sind nicht enthalten.</summary>
public sealed record SharedList(int Format, string Name, string? GameVersion, List<SharedMod> Mods, List<OwnOrderRule> Rules, BodyChoice? Body)
{
    public const string FileType = ".nordcore";
    internal const int CurrentFormat = 1;
    private const long MaxSize = 5 * 1024 * 1024;

    /// <exception cref="InvalidDataException">Keine lesbare Mod-Liste.</exception>
    public static SharedList Load(string file)
    {
        // Die Datei stammt von Fremden, deshalb nichts Unvollständiges durchlassen.
        if (new FileInfo(file).Length > MaxSize)
        {
            throw new InvalidDataException("Diese Datei ist zu groß für eine Mod-Liste.");
        }

        SharedList? list;
        try
        {
            list = JsonFile.Read<SharedList>(file);
        }
        catch (InvalidDataException)
        {
            list = null;
        }

        if (list?.Format > CurrentFormat)
        {
            throw new InvalidDataException("Diese Mod-Liste stammt aus einer neueren Version von NordCore.");
        }

        return list is { Format: CurrentFormat, Name: not null, Mods: not null, Rules: not null, Body: null or { Preset: not null, Variants: not null } }
            && list.Mods.All(mod => mod is { Name: not null, ArchiveName: not null, ArchiveHash: not null } && mod.Choices?.Contains(null!) != true)
            && list.Rules.All(rule => rule is { Plugin: not null, After: not null })
            ? list : throw new InvalidDataException("Das ist keine Mod-Liste von NordCore.");
    }

    public void Save(string file) => JsonFile.Write(file, this);
}
