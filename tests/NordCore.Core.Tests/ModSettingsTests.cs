using System.Text.Json;
using System.Text.RegularExpressions;
using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class ModSettingsTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly ProfileStore _profiles;
    private readonly ModManager _manager;
    private int _archives;

    public ModSettingsTests()
    {
        Directory.CreateDirectory(Path.Combine(_temp, "game", "Data"));
        Directory.CreateDirectory(Path.Combine(_temp, "ini"));
        Directory.CreateDirectory(Path.Combine(_temp, "plugins"));
        File.WriteAllText(Path.Combine(_temp, "ini", "Skyrim.ini"), "");
        File.WriteAllText(Path.Combine(_temp, "ini", "SkyrimPrefs.ini"), "");
        _profiles = ProfileStore.Open(Path.Combine(_temp, "profiles"), Path.Combine(_temp, "ini"), Path.Combine(_temp, "plugins"));
        _manager = new ModManager(
            _profiles, new ModLibrary(Path.Combine(_temp, "mods")),
            new ModDeployer(Path.Combine(_temp, "game"), Path.Combine(_temp, "deployed.json"), Path.Combine(_temp, "replaced")),
            new Version(1, 7, 104, 0), runtime: ScriptRuntime.Shipped);
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private string Deployed => Path.Combine(_temp, "game", "Data", "NordCore", "Mods", "settings.json");

    private static IReadOnlyList<ModSetting> Read(string settings) => ModSettings.Read(JsonDocument.Parse($$"""{ "settings": {{settings}} }""").RootElement);

    private ModArchive Archive(string settings) => ModArchive.Open(Zip(_temp, $"{++_archives}.skmod",
        ("mod.json", Text($$"""{ "skmod": 1, "id": "a", "name": "A", "settings": {{settings}} }""")), ("scripts/main.lua", Text("print(1)"))));

    private Mod Import(string settings)
    {
        using var archive = Archive(settings);
        var mod = _manager.Import(archive, ModAnalysis.Of(archive));
        _manager.SetEnabled(mod, true);
        return mod;
    }

    private void Set(Mod mod, params (string Id, object Value)[] values) => _manager.SetSettings(mod, values.ToDictionary(item => item.Id, item => item.Value));

    [Fact]
    public void Arten_werden_erkannt()
    {
        var settings = Read("""
            { "gold": 10, "part": { "value": 1, "step": 0.5, "max": 3, "name": " Anteil ", "hint": "Hinweis" }, "flag": true, "text": "a",
              "mode": { "value": "b", "options": ["a", "b"] }, "key": { "value": "f6", "key": true } }
            """);
        Assert.Equal([ModSettingKind.Number, ModSettingKind.Number, ModSettingKind.Switch, ModSettingKind.Text, ModSettingKind.Choice, ModSettingKind.Key], settings.Select(setting => setting.Kind));
        Assert.Equal([true, false], settings.Take(2).Select(setting => setting.Whole));
        Assert.Equal(("gold", "Anteil", "Hinweis"), (settings[0].Name, settings[1].Name, settings[1].Hint));
        Assert.Equal("F6", settings[5].Default);
        Assert.Equal(2.5, settings[1].ParseNumber(" 2,5"));
        Assert.Equal(2.5, settings[1].ParseNumber("2.5"));
        Assert.Null(settings[1].ParseNumber("3,5"));
        // Der Punkt als Tausendertrenner darf nicht still zu 1 werden.
        Assert.Null(settings[0].ParseNumber("1.000"));
        Assert.Null(settings[0].ParseNumber("viel"));
        Assert.Null(settings[0].ParseNumber("NaN"));
    }

    [Theory]
    [InlineData("""[1]""", "geschweifte Klammern")]
    [InlineData("""{ "a": [1] }""", "„a“: Der Wert muss")]
    [InlineData("""{ "a": {} }""", "fehlt „value“")]
    [InlineData("""{ "a": { "value": 1, "mni": 0 } }""", "„mni“ gibt es nicht")]
    [InlineData("""{ "a": { "value": 1, "min": 2 } }""", "nicht zwischen")]
    [InlineData("""{ "a": { "value": 1, "step": 0 } }""", "größer als 0")]
    [InlineData("""{ "a": { "value": "x", "max": 2 } }""", "nur bei Zahlen")]
    [InlineData("""{ "a": { "value": 1, "options": ["x"] } }""", "nur bei Texten")]
    [InlineData("""{ "a": { "value": "x", "options": ["y"] } }""", "nicht in „options“")]
    [InlineData("""{ "a": { "value": "Escape", "key": true } }""", "kennt NordCore nicht")]
    public void Fehler_nennen_Stelle_und_Grund(string settings, string expected)
    {
        using var archive = Archive(settings);
        Assert.Contains(expected, ModAnalysis.Of(archive).Problem);
    }

    [Fact]
    public void Tasten_sind_dieselben_wie_im_Spielteil()
    {
        var source = File.ReadAllText(Path.Combine(Root(), "runtime", "src", "keys.rs"));
        var named = Regex.Matches(source[..source.IndexOf("];")], "\\(\"(\\w+)\", 0x").Select(match => match.Groups[1].Value).ToList();
        Assert.Equal(16, named.Count);
        Assert.Equal(named, ModKeys.All.Skip(36 + 12 + 10).Select(key => key.Name));
    }

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(file, "..", "..", ".."));

    [Fact]
    public void Geaenderte_Werte_kommen_ins_Spiel_und_Standardwerte_nehmen_sie_zurueck()
    {
        var mod = Import("""{ "gold": 10, "flag": true }""");
        Assert.False(File.Exists(Deployed));
        Set(mod, ("gold", 50.0), ("flag", true));
        Assert.Equal("""{"a":{"gold":50}}""", Regex.Replace(File.ReadAllText(Deployed), "\\s", ""));
        Set(mod, ("gold", 60.0), ("flag", false));
        Assert.Equal("""{"a":{"gold":60,"flag":false}}""", Regex.Replace(File.ReadAllText(Deployed), "\\s", ""));
        Assert.Equal(60.0, _manager.SettingValuesOf(mod)["gold"]);
        Assert.Equal(false, _manager.SettingValuesOf(mod)["flag"]);
        Set(mod, ("gold", 10.0), ("flag", true));
        Assert.False(File.Exists(Deployed));
    }

    [Fact]
    public void Werte_gelten_je_Profil()
    {
        var mod = Import("""{ "gold": 10 }""");
        Set(mod, ("gold", 50.0));
        var first = _profiles.Active;
        var next = _manager.CreateProfile("Neu");
        _profiles.Activate(next);
        _manager.Sync();
        Assert.Equal(10.0, _manager.SettingValuesOf(mod)["gold"]);
        Assert.False(File.Exists(Deployed));
        _profiles.Activate(_profiles.Profiles.Single(profile => profile.Id == first.Id));
        _manager.Sync();
        Assert.Equal(50.0, _manager.SettingValuesOf(mod)["gold"]);
        Assert.True(File.Exists(Deployed));
    }

    [Fact]
    public void Update_behaelt_passende_Werte_und_verwirft_unpassende()
    {
        var mod = Import("""{ "gold": 10, "level": 1 }""");
        Set(mod, ("gold", 50.0), ("level", 9.0));
        using var archive = Archive("""{ "gold": 20, "level": { "value": 2, "max": 5 }, "neu": "x" }""");
        mod = _manager.Reinstall(mod, archive, ModAnalysis.Of(archive));
        var values = _manager.SettingValuesOf(mod);
        Assert.Equal((50.0, 2.0, "x"), ((double)values["gold"], (double)values["level"], (string)values["neu"]));
    }

    [Fact]
    public void Ohne_Skripte_gibt_es_nichts_einzustellen()
    {
        using var archive = ModArchive.Open(Zip(_temp, "b.skmod", ("mod.json", Text("""{ "skmod": 1, "id": "b", "name": "B", "settings": { "x": 1 } }""")), ("data/textures/a.dds", Text("a"))));
        Assert.Empty(_manager.SettingsOf(_manager.Import(archive, ModAnalysis.Of(archive))));
    }
}
