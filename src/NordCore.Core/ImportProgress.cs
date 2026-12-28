namespace NordCore.Core;

public enum ImportStep
{
    Extract,
    Convert,
    Finish,
    Clean,
}

/// <summary>Stand eines Imports. Done und Total sind Bytes, im Schritt Convert Dateien.</summary>
public sealed record ImportProgress(ImportStep Step, long Done, long Total, int Files, int FileCount, string File)
{
    public double Share => Total <= 0 ? 0 : Math.Clamp((double)Done / Total, 0, 1);
}
