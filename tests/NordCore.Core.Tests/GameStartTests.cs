namespace NordCore.Core.Tests;

public class GameStartTests
{
    private static readonly DateTime T0 = new(2026, 1, 1);

    [Fact]
    public void Normaler_Ablauf_ohne_Meldung()
    {
        var session = new GameSession();
        session.BeginStart(T0);
        Assert.Equal(GameState.Starting, session.State);

        Assert.Null(session.Update(true, false, T0.AddSeconds(5)));
        Assert.Equal(GameState.Running, session.State);

        Assert.Null(session.Update(false, false, T0.AddMinutes(30)));
        Assert.Equal(GameState.Idle, session.State);
    }

    [Fact]
    public void Schnelles_Ende_wird_gemeldet()
    {
        var session = new GameSession();
        session.Update(true, false, T0);
        Assert.Contains("wenigen Sekunden", session.Update(false, false, T0.AddSeconds(3)));
    }

    [Fact]
    public void Zeitlimit_greift_aber_nicht_bei_offenem_Launcher()
    {
        var session = new GameSession();
        session.BeginStart(T0);
        Assert.Null(session.Update(false, true, T0.AddMinutes(5)));
        Assert.Equal(GameState.Starting, session.State);

        Assert.NotNull(session.Update(false, false, T0.AddMinutes(6)));
        Assert.Equal(GameState.Idle, session.State);
    }

    [Fact]
    public void Geoeffneter_Launcher_gilt_als_Start()
    {
        var session = new GameSession();
        Assert.Null(session.Update(false, true, T0));
        Assert.Equal(GameState.Starting, session.State);
    }

    [Theory]
    [InlineData(GameStore.Steam, true, true, @"C:\Spiel\SkyrimSE.exe")]
    [InlineData(GameStore.Steam, false, true, "steam://rungameid/489830")]
    [InlineData(GameStore.Steam, true, false, "steam://rungameid/489830")]
    [InlineData(GameStore.Gog, false, true, @"C:\Spiel\SkyrimSE.exe")]
    [InlineData(GameStore.Gog, false, false, @"C:\Spiel\SkyrimSELauncher.exe")]
    public void Startweg_passt_zum_Store(GameStore store, bool steamRunning, bool hasSettings, string expected)
    {
        var game = new GameInstallation(@"C:\Spiel", store, null);
        Assert.Equal(expected, GameLauncher.CreateStartInfo(game, steamRunning, hasSettings).FileName);
    }

    [Theory]
    [InlineData(GameStore.Steam, true, "skse64_loader.exe")]
    [InlineData(GameStore.Gog, true, "skse64_loader.exe")]
    [InlineData(GameStore.Gog, false, "SkyrimSELauncher.exe")]
    public void SKSE_startet_ueber_sein_eigenes_Programm(GameStore store, bool hasSettings, string expected)
    {
        var info = GameLauncher.CreateStartInfo(new GameInstallation(@"C:\Spiel", store, null), steamRunning: false, hasSettings, withSkse: true);
        Assert.Equal(Path.Combine(@"C:\Spiel", expected), info.FileName);
    }

    [Fact]
    public async Task Auf_Steam_wird_gewartet_bis_es_zweimal_bereit_ist()
    {
        var answers = new Queue<bool>([false, true, false, true, true, false]);
        Assert.True(await SteamClient.WaitAsync(answers.Dequeue, TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(1), default));
        Assert.Single(answers);
    }

    [Fact]
    public async Task Warten_auf_Steam_endet_nach_der_Frist_oder_beim_Schliessen()
    {
        Assert.False(await SteamClient.WaitAsync(() => false, TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(5), default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SteamClient.WaitAsync(() => false, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(10), new CancellationToken(true)));
    }

    [Fact]
    public void GOG_braucht_kein_Steam() => Assert.False(SteamClient.IsMissingFor(new GameInstallation(@"C:\Spiel", GameStore.Gog, null)));

    [Fact]
    public void Verschwundener_Ordner_liefert_Meldung()
    {
        var game = new GameInstallation(@"C:\GibtEsNicht-NordCore", GameStore.Gog, null);
        Assert.Contains("SkyrimSE.exe", GameLauncher.Start(game));
    }
}
