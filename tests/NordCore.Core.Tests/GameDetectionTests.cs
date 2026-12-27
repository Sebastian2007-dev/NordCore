namespace NordCore.Core.Tests;

public sealed class GameDetectionTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("nordcore-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string CreateGame(string relativePath, params string[] extraFiles)
    {
        var folder = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.Combine(folder, "Data"));
        // Die eigene DLL dient als EXE mit echter Versionsinformation.
        File.Copy(typeof(AppInfo).Assembly.Location, Path.Combine(folder, GameInstallation.ExecutableName));
        File.WriteAllText(Path.Combine(folder, "Data", "Skyrim.esm"), "");
        foreach (var file in extraFiles)
        {
            File.WriteAllText(Path.Combine(folder, file), "");
        }

        return folder;
    }

    [Theory]
    [InlineData("steam_api64.dll", GameStore.Steam)]
    [InlineData("Galaxy64.dll", GameStore.Gog)]
    [InlineData("goggame-123.info", GameStore.Gog)]
    [InlineData("anderes.txt", GameStore.Unknown)]
    public void Gueltiger_Ordner_liefert_Version_und_Store(string file, GameStore store)
    {
        var game = GameInstallation.Inspect(CreateGame("spiel", file), out var error);

        Assert.Null(error);
        Assert.Equal(store, game!.Store);
        Assert.Equal(AppInfo.Version, game.Version!.ToString(3));
    }

    [Fact]
    public void Ungueltige_Ordner_liefern_eine_Meldung()
    {
        Assert.Null(GameInstallation.Inspect(Path.Combine(_root, "fehlt"), out var error));
        Assert.Contains("SkyrimSE.exe", error);

        var broken = CreateGame("kaputt");
        File.Delete(Path.Combine(broken, "Data", "Skyrim.esm"));
        Assert.Null(GameInstallation.Inspect(broken, out error));
        Assert.Contains("Skyrim.esm", error);
    }

    [Fact]
    public void Steam_findet_Spiel_in_zweiter_Bibliothek()
    {
        var steam = Path.Combine(_root, "Steam");
        var library = Path.Combine(_root, "Bibliothek");
        var game = CreateGame(@"Bibliothek\steamapps\common\Skyrim Special Edition");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        File.WriteAllText(
            Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
            $"\"libraryfolders\" {{ \"1\" {{ \"path\"\t\t\"{library.Replace(@"\", @"\\")}\" }} }}");
        File.WriteAllText(
            Path.Combine(library, "steamapps", "appmanifest_489830.acf"),
            "\"AppState\" { \"installdir\"\t\t\"Skyrim Special Edition\" }");

        Assert.Equal([game], GameScanner.FindSteamFolders(steam));
    }

    [Fact]
    public void Collect_behaelt_hoechstens_ein_gueltiges_Spiel_pro_Store()
    {
        var steam = CreateGame("steam");
        var gog = CreateGame("gog");

        var found = GameScanner.Collect(
        [
            (Path.Combine(_root, "fehlt"), GameStore.Steam),
            (steam, GameStore.Steam),
            (CreateGame("steam2"), GameStore.Steam),
            (gog, GameStore.Gog),
        ]);

        Assert.Equal([steam, gog], found.Select(game => game.Folder));
    }

    [Fact]
    public void Einstellungen_ueberleben_Neustart_und_beschaedigte_Datei()
    {
        var file = Path.Combine(_root, "neu", "settings.json");
        Assert.Null(AppSettings.Load(file).GameFolder);

        new AppSettings { GameFolder = @"C:\Spiel" }.Save(file);
        Assert.Equal(@"C:\Spiel", AppSettings.Load(file).GameFolder);

        File.WriteAllText(file, "{ kaputt");
        Assert.Null(AppSettings.Load(file).GameFolder);
    }
}
