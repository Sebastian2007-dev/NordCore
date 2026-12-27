using System.Net;
using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class LoadOrderTests : IDisposable
{
    private const string Prelude = """
        common:
          - &fehlt
            type: warn
            content:
              - lang: en
                text: 'Get {0}.'
              - lang: de
                text: 'Hole **{0}**.'
        """;

    private const string Rules = """
        # Kommentar
        prelude:
          alt: &nieBenutzt [ ]
        globals:
          - type: error
            content: 'Kein Loader'
            condition: 'not file("../loader.exe")'
        groups:
          - name: Früh
          - name: default
            after: [ Früh ]
          - name: Zwischen
            after: [ default ]
          - name: Spät
            after: [ Zwischen ]
        plugins:
          - name: 'Spaet.esp'
            group: Spät
          - name: 'Frueh.*\.esp'
            group: Früh
          - name: 'A.esp'
            after:
              - 'Z.esp'
              - name: 'Y.esp'
                condition: 'active("Nie.esp")'
            req:
              - name: 'Fehlt.esp'
                display: '[Die Fehlende](https://example.com)'
              - 'CalienteTools/BodySlide/BodySlide.exe'
            inc: [ 'Z.esp', 'Nie.esp' ]
            msg:
              - <<: *fehlt
                subs: [ '[Patch](https://example.com)' ]
                condition: 'active("Z.esp") and not active("Patch( [12])?\.esp")'
              - type: say
                content: 'Nur ein Tipp'
        """;

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly string _data;

    public LoadOrderTests()
    {
        _data = Directory.CreateDirectory(Path.Combine(_temp, "game", "Data")).FullName;
        foreach (var file in new[] { "Skyrim.ini", "SkyrimPrefs.ini" })
        {
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(_temp, "ini")).FullName, file), "");
        }
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private ModPlugin Add(string name, bool master = false, string[]? masters = null, params uint[] records)
    {
        File.WriteAllBytes(Path.Combine(_data, name), [.. Plugin(master, masters ?? []), .. records.SelectMany(Record)]);
        return ModPlugin.Read(Path.Combine(_data, name));
    }

    private static byte[] Record(uint id) => [.. "MISC"u8, .. new byte[8], .. BitConverter.GetBytes(id), .. new byte[8]];

    private LoadOrder Order(params ModPlugin[] plugins) => LoadOrder.Create(
        plugins, LoadOrderRules.Parse(Rules, Prelude), new RuleContext(_data, plugins.Select(plugin => plugin.Name)), name => Path.Combine(_data, name));

    [Fact]
    public void Sortiert_nach_Mastern_Regeln_und_Gruppen()
    {
        var order = Order(
            Add("Spaet.esp"), Add("A.esp"), Add("Y.esp"), Add("Z.esp"), Add("Braucht B.esp", masters: ["B.esp"]), Add("B.esp"),
            Add("Frueh 1.esp"), Add("Master.esm", master: true));
        Assert.Equal(["Master.esm", "Frueh 1.esp", "Z.esp", "A.esp", "Y.esp", "B.esp", "Braucht B.esp", "Spaet.esp"], order.Plugins);
    }

    [Fact]
    public void Wer_weniger_veraendert_laedt_spaeter()
    {
        string[] skyrim = ["Skyrim.esm"];
        // Id 0x01… ist ein eigener Eintrag und keine Überschneidung.
        var order = Order(Add("Klein.esp", masters: skyrim, records: [1]), Add("Fremd.esp", masters: skyrim, records: [9, 0x01000001]), Add("Gross.esp", masters: skyrim, records: [1, 2, 3]));
        Assert.Equal(["Gross.esp", "Klein.esp", "Fremd.esp"], order.Plugins);
    }

    [Fact]
    public void Master_gehen_auch_widerspruechlichen_Regeln_vor()
    {
        var order = Order(Add("Z.esp", masters: ["A.esp"]), Add("A.esp"));
        Assert.Equal(["A.esp", "Z.esp"], order.Plugins);
    }

    [Fact]
    public void Nennt_Probleme_auf_Deutsch()
    {
        var notes = Order(Add("A.esp"), Add("Z.esp")).Notes;
        Assert.Equal(
            [
                new(null, true, "Kein Loader"),
                new("A.esp", true, "Braucht Die Fehlende (Fehlt.esp), das hier fehlt.", new("Fehlt.esp", "Die Fehlende", "https://example.com")),
                new("A.esp", true, "Verträgt sich nicht mit Z.esp."),
                new("A.esp", false, "Hole Patch."),
            ],
            notes);

        File.WriteAllText(Path.Combine(_temp, "game", "loader.exe"), "");
        Assert.DoesNotContain(Order(Add("A.esp"), Add("Z.esp"), Add("Patch 1.esp")).Notes, note => note.Text is "Hole Patch." or "Kein Loader");
    }

    [Theory]
    [InlineData("active(\"A.esp\") or active(\"X.esp\") and active(\"X.esp\")", true)]
    [InlineData("(active(\"A.esp\") or active(\"X.esp\")) and active(\"X.esp\")", false)]
    [InlineData("not (active(\"X.esp\") or not active(\"a.ESP\"))", true)]
    [InlineData("many(\"[AB]\\.esp\")", true)]
    [InlineData("many(\"A.*\")", false)]
    [InlineData("file(\"sub/T.*\\.txt\") and file(\"../wurzel.txt\")", true)]
    [InlineData("file(\"../../geheim.txt\")", false)]
    [InlineData("checksum(\"zahl.txt\", CBF43926)", true)]
    [InlineData("checksum(\"zahl.txt\", 1)", false)]
    [InlineData("version(\"Mit Version.esp\", >=, \"1.2\") and version(\"Mit Version.esp\", \"1.3\", <)", true)]
    [InlineData("version(\"A.esp\", <, \"9\")", false)]
    [InlineData("is_master(\"A.esp\") or is_master(\"fehlt.esm\")", false)]
    [InlineData("kommt_spaeter(\"x\")", false)]
    [InlineData("active(\"A.esp\"", false)]
    public void Wertet_Bedingungen_aus(string condition, bool expected)
    {
        Add("A.esp");
        Add("B.esp");
        File.WriteAllBytes(Path.Combine(_data, "Mit Version.esp"), [.. "TES4"u8, .. BitConverter.GetBytes(6 + 14), .. new byte[16], .. "SNAM"u8, 14, 0, .. "Version 1.2.5\0"u8]);
        File.WriteAllText(Path.Combine(_data, "zahl.txt"), "123456789");
        File.WriteAllText(Path.Combine(_temp, "geheim.txt"), "");
        File.WriteAllText(Path.Combine(_temp, "game", "wurzel.txt"), "");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(_data, "sub")).FullName, "Text.txt"), "");
        Assert.Equal(expected, new RuleContext(_data, ["A.esp", "B.esp"]).IsTrue(condition));
    }

    [Theory]
    [InlineData("1.2", "1.2.0", 0)]
    [InlineData("1.10", "1.9", 1)]
    [InlineData("1.0-beta", "1.0", -1)]
    [InlineData("1.1A", "1.1", 1)]
    [InlineData("1.1A", "1.2", -1)]
    [InlineData("0, 2, 0, 12", "0.2.0.12", 0)]
    [InlineData("1.0.0-alpha", "1.0.0-Beta", -1)]
    public void Vergleicht_Versionen(string a, string b, int expected)
    {
        Assert.Equal(expected, Math.Sign(RuleCondition.CompareVersions(a, b)));
        Assert.Equal(-expected, Math.Sign(RuleCondition.CompareVersions(b, a)));
    }

    private sealed class Answers(Func<string, string?> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(answer(request.RequestUri!.AbsolutePath) is { } text
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    [Fact]
    public async Task Regeln_werden_geladen_und_ein_Fehler_behaelt_die_alten()
    {
        string? masterlist = null;
        LoadOrderRuleStore Store() => new(Path.Combine(_temp, "rules"), () => new Answers(path => path.EndsWith("prelude.yaml") ? Prelude : masterlist));
        var store = Store();
        await store.Refresh(TimeSpan.FromSeconds(10));
        Assert.Null(store.Load());

        masterlist = Rules;
        await store.Refresh(TimeSpan.FromSeconds(10));
        Assert.False(store.IsOutdated);
        Assert.Equal("Spät", Store().Load()!.For("spaet.ESP").Group);

        masterlist = "plugins: [";
        await Assert.ThrowsAsync<InvalidDataException>(() => store.Update());
        Assert.NotNull(Store().Load());
    }

    [Fact]
    public async Task Plugins_Datei_folgt_den_Regeln()
    {
        var store = new LoadOrderRuleStore(Path.Combine(_temp, "rules"), () => new Answers(path => path.EndsWith("prelude.yaml") ? Prelude : Rules));
        var plugins = Directory.CreateDirectory(Path.Combine(_temp, "plugins")).FullName;
        var profiles = ProfileStore.Open(Path.Combine(_temp, "profiles"), Path.Combine(_temp, "ini"), plugins);
        File.WriteAllText(profiles.PluginsFile, "*Fremd.esp\r\n");
        var manager = new ModManager(
            profiles, new ModLibrary(Path.Combine(_temp, "mods")),
            new ModDeployer(Path.Combine(_temp, "game"), Path.Combine(_temp, "deployed.json"), Path.Combine(_temp, "replaced")), rules: store);
        foreach (var name in new[] { "Spaet.esp", "A.esp", "Z.esp" })
        {
            using var archive = ModArchive.Open(Zip(_temp, name + ".zip", (name, Plugin(false))));
            manager.SetEnabled(manager.Import(archive, ModAnalysis.Of(archive)), true);
        }

        Assert.False(manager.Order.HasRules);
        Assert.Equal(["*Fremd.esp", "*Spaet.esp", "*A.esp", "*Z.esp"], File.ReadAllLines(profiles.PluginsFile));

        await store.Refresh(TimeSpan.FromSeconds(10));
        manager.Sync();
        Assert.True(manager.Order.HasRules);
        Assert.Equal(["*Fremd.esp", "*Z.esp", "*A.esp", "*Spaet.esp"], File.ReadAllLines(profiles.PluginsFile));
    }
}
