using System.Diagnostics;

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

    [Theory]
    [InlineData(GameStore.Steam, true, false, "SkyrimSE.exe", true)]
    [InlineData(GameStore.Gog, true, false, "SkyrimSE.exe", true)]
    [InlineData(GameStore.Gog, false, false, "SkyrimSELauncher.exe", false)]
    [InlineData(GameStore.Steam, true, true, "skse64_loader.exe", false)]
    public void Eigener_Spielteil_startet_ohne_SKSE(GameStore store, bool hasSettings, bool withSkse, string expected, bool marked)
    {
        var info = GameLauncher.CreateStartInfo(new GameInstallation(@"C:\Spiel", store, null), steamRunning: false, hasSettings, withSkse, @"C:\Spiel\Data\NordCore.dll");
        Assert.Equal((Path.Combine(@"C:\Spiel", expected), marked), (info.FileName, info.Environment.ContainsKey(RuntimeStarter.Marker)));
    }

    // Kleine Windows-Programme ohne Fenster stehen hier für das Spiel.
    private static ProcessStartInfo Program(string name) => new(Path.Combine(Environment.SystemDirectory, name))
    {
        WorkingDirectory = Environment.SystemDirectory, Environment = { [RuntimeStarter.Marker] = "1" },
    };

    [Fact]
    public void Spielteil_wird_vor_dem_ersten_Schritt_geladen()
    {
        // Diese Windows-Bibliothek passt in jedes Programm. Den eigenen Spielteil prüft der nächste Test.
        Assert.Null(RuntimeStarter.Start(Program("where.exe"), Path.Combine(Environment.SystemDirectory, "version.dll")));
    }

    [Fact]
    public void Ohne_geladenen_Spielteil_laeuft_auch_kein_Spiel()
    {
        var info = Program("where.exe");
        Assert.Contains("fehlt im Spielordner", RuntimeStarter.Start(info, @"C:\gibt-es-nicht.dll"));
        Assert.Contains("nicht geladen", RuntimeStarter.Start(info, Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts")));
        Assert.Contains("nicht gestartet", RuntimeStarter.Start(new ProcessStartInfo(@"C:\gibt-es-nicht.exe"), Path.Combine(Environment.SystemDirectory, "version.dll")));
        // Der Spielteil lehnt Programme ab, in die er sich nicht einklinken kann.
        Assert.Contains("nicht geladen", RuntimeStarter.Start(info, Path.Combine(AppContext.BaseDirectory, "runtime", ScriptRuntime.FileName)));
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
