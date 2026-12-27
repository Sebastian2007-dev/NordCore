namespace NordCore.Core.Tests;

public sealed class GraphicsSettingsTests : IDisposable
{
    private const string Prefs =
        "[Display]\r\nfShadowDistance=3000.0000\r\nbUseTAA=1\r\nbFXAAEnabled=0\r\nbFull Screen=1\r\nbBorderless=1\r\n"
        + "iSize H=1200\r\niSize W=1920\r\n[Launcher]\r\nsD3DDevice=\"Karte \u00e4\"\r\n";

    private readonly string _root = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly string _prefsFile;

    public GraphicsSettingsTests()
    {
        _prefsFile = Path.Combine(_root, "SkyrimPrefs.ini");
        File.WriteAllText(_prefsFile, Prefs, System.Text.Encoding.Latin1);
        foreach (var (name, distance) in new[] { ("Low", 3000), ("Medium", 3000), ("High", 8000), ("Ultra", 10000) })
        {
            File.WriteAllText(
                Path.Combine(_root, name + ".ini"),
                $"[Display]\nfShadowDistance={distance}\nbUseTAA={(name == "Low" ? 0 : 1)}\n[ImageSpace]\nbLensFlare=1");
        }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private GraphicsSettings Load() => GraphicsSettings.Load(_root, _root, [(1280, 720)]);

    private static GraphicsOption Option(GraphicsSettings settings, string name) =>
        settings.Options.Single(option => option.Name == name);

    [Fact]
    public void Aktuelle_Werte_werden_erkannt()
    {
        var settings = Load();
        string? Current(string name) => Option(settings, name).Current(settings.Ini)?.Name;

        Assert.Equal("Niedrig / Mittel", Current("Schattendistanz"));
        Assert.Equal("1920 × 1200", Current("Auflösung"));
        Assert.Equal("Vollbild", Current("Anzeigemodus"));
        Assert.Equal("TAA (beste Qualität)", Current("Kantenglättung"));
        Assert.Null(Current("Gesamtqualität"));
    }

    [Fact]
    public void Nur_Ein_Aus_Optionen_sind_Schalter()
    {
        var settings = Load();
        Assert.True(Option(settings, "Tiefenunschärfe").IsSwitch);
        Assert.False(Option(settings, "Kantenglättung").IsSwitch);
        Assert.False(Option(settings, "Schattendistanz").IsSwitch);
    }

    [Fact]
    public void Preset_setzt_Werte_und_laesst_Aufloesung_in_Ruhe()
    {
        var settings = Load();
        var quality = Option(settings, "Gesamtqualität");
        quality.Choices.Single(choice => choice.Name == "Ultra").Apply(settings.Ini);

        Assert.Equal("Ultra", quality.Current(settings.Ini)?.Name);
        Assert.Equal("10000", settings.Ini.Get(new("Display", "fShadowDistance")));
        Assert.Equal("1920", settings.Ini.Get(new("Display", "iSize W")));
        // Preset schreibt [ImageSpace], das Spiel [Imagespace].
        Assert.Equal("1", settings.Ini.Get(new("Imagespace", "bLensFlare")));
    }

    [Fact]
    public void Speichern_aendert_nur_Gewaehltes_und_bewahrt_das_Original()
    {
        var settings = Load();
        Option(settings, "Anzeigemodus").Choices.Single(choice => choice.Name == "Fenster").Apply(settings.Ini);
        settings.Save();
        Option(settings, "Kantenglättung").Choices.Single(choice => choice.Name == "Aus").Apply(settings.Ini);
        settings.Save();

        var expected = Prefs.Replace("bFull Screen=1", "bFull Screen=0").Replace("bBorderless=1", "bBorderless=0")
            .Replace("bUseTAA=1", "bUseTAA=0");
        Assert.Equal(expected, File.ReadAllText(_prefsFile, System.Text.Encoding.Latin1));
        Assert.Equal(Prefs, File.ReadAllText(settings.BackupFile, System.Text.Encoding.Latin1));
    }

    [Fact]
    public void Fehlende_Eintraege_landen_im_richtigen_Abschnitt()
    {
        var ini = IniFile.Parse("[A]\r\nx=1\r\n\r\n[B]\r\ny=2\r\n");
        ini.Set(new("a", "neu"), "3");
        ini.Set(new("C", "z"), "4");
        Assert.Equal("[A]\r\nx=1\r\nneu=3\r\n\r\n[B]\r\ny=2\r\n[C]\r\nz=4\r\n", ini.ToString());
    }

    [Fact]
    public void Hauptmonitor_liefert_plausible_Aufloesungen()
    {
        Assert.All(DisplayModes.Primary(), size => Assert.InRange(size.Width, 800, 16384));
    }
}
