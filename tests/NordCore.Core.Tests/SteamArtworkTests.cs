namespace NordCore.Core.Tests;

public sealed class SteamArtworkTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("nordcore-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData(@"489830\library_hero.jpg")]
    [InlineData(@"489830\abc123\library_hero.jpg")]
    [InlineData("489830_library_hero.jpg")]
    public void Findet_Titelbild_in_allen_Steam_Varianten(string relativePath)
    {
        var file = Path.Combine(_root, "appcache", "librarycache", relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "");

        Assert.Equal(file, SteamArtwork.FindHero(_root));
    }

    [Fact]
    public void Ohne_Steam_oder_Bild_gibt_es_null()
    {
        Assert.Null(SteamArtwork.FindHero(null));
        Assert.Null(SteamArtwork.FindHero(_root));
    }
}
