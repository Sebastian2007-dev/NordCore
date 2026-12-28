using System.Net;
using System.Text;
using Microsoft.Win32;
using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class NexusTests : IDisposable
{
    private const string FilesJson = """
        {"files":[
          {"file_id":10,"name":"Haupt","version":"1.0","category_id":4,"file_name":"Haupt-7-1-0-1700000000.zip","size_kb":1,"uploaded_timestamp":1700000000},
          {"file_id":11,"name":"Haupt","version":"1.1","category_id":4,"file_name":"b.zip","uploaded_timestamp":1700000100},
          {"file_id":12,"name":"Haupt","version":"2.0","category_id":1,"file_name":"c.zip","uploaded_timestamp":1700000200},
          {"file_id":20,"name":"Zusatz","version":"1","category_id":3,"file_name":"d.zip","uploaded_timestamp":1700000050}],
         "file_updates":[{"old_file_id":10,"new_file_id":11},{"old_file_id":11,"new_file_id":12}]}
        """;

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly string _registry = $@"Software\NordCore-Test-{Guid.NewGuid():N}";

    public void Dispose()
    {
        Directory.Delete(_temp, recursive: true);
        Registry.CurrentUser.DeleteSubKeyTree(_registry, throwOnMissingSubKey: false);
    }

    private sealed class Answers(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            return Task.FromResult(answer(request));
        }
    }

    private static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text) };

    private static NexusClient Client(Func<HttpRequestMessage, HttpResponseMessage> answer) => new(() => "geheim", new Answers(answer));

    private static string FileJson(string name) => $$"""{"file_id":12,"name":"Haupt","version":"2.0","category_id":1,"file_name":"{{name}}","uploaded_timestamp":1700000200}""";

    private NexusDownloads Downloads(Func<HttpRequestMessage, HttpResponseMessage> server, string name = "Haupt-7-2-0-1700000200.zip") => new(
        Client(request => Json(request.RequestUri!.AbsolutePath.EndsWith("download_link.json") ? """[{"URI":"https://cdn.example/x/datei.zip?md5=1"}]""" : FileJson(name))),
        Path.Combine(_temp, "downloads"), Path.Combine(_temp, "downloads.json"), new Answers(server));

    [Fact]
    public void Link_wird_gelesen_und_Fremdes_abgelehnt()
    {
        Assert.Equal(new NexusLink(7, 12, "a+b", 1700000000), NexusLink.Parse("nxm://SkyrimSpecialEdition/mods/7/files/12?key=a%2Bb&expires=1700000000&user_id=5"));
        Assert.Equal(new NexusLink(7, 12, null, null), NexusLink.Parse("nxm://skyrimspecialedition/mods/7/files/12"));
        foreach (var bad in new[]
        {
            "https://www.nexusmods.com/", "nxm://fallout4/mods/7/files/12", "nxm://skyrimspecialedition/collections/x/revisions/1",
            "nxm://skyrimspecialedition/mods/7/files/../../1", "nxm://skyrimspecialedition/mods/99999999999/files/1", "x",
        })
        {
            Assert.Throws<InvalidDataException>(() => NexusLink.Parse(bad));
        }
    }

    [Fact]
    public void Herkunft_steht_im_Dateinamen()
    {
        Assert.Equal(new NexusSource(30174, null, DateTimeOffset.FromUnixTimeSeconds(1700000000).UtcDateTime), NexusSource.FromFileName("CBBE 3BA-30174-2-54-1700000000 (1).7z"));
        Assert.Equal(new NexusSource(53000, null, new DateTime(2026, 12, 6, 13, 45, 0, DateTimeKind.Utc)), NexusSource.FromFileName("MCM Helper 53000 1.6.0 2026-12-06T13-45Z a1b2c3.zip"));
        Assert.Null(NexusSource.FromFileName("Pama Interactive.7z"));
        Assert.Null(NexusSource.FromFileName("skse64_2_03_01.7z"));
    }

    [Fact]
    public async Task Anfragen_tragen_den_Schluessel_und_Fehler_nennen_den_Grund()
    {
        HttpRequestMessage? seen = null;
        var user = await Client(request =>
        {
            seen = request;
            return Json("""{"name":"Dovahkiin","is_premium":false}""");
        }).Validate();
        Assert.Equal(new NexusUser("Dovahkiin", false), user);
        Assert.Equal("https://api.nexusmods.com/v1/users/validate.json", seen!.RequestUri!.AbsoluteUri);
        Assert.Equal("geheim", seen.Headers.GetValues("apikey").Single());
        Assert.StartsWith("NordCore/", seen.Headers.UserAgent.ToString());

        foreach (var (code, part) in new[] { (401, "Schlüssel"), (403, "Premium"), (404, "nicht mehr"), (410, "abgelaufen"), (429, "Stunde"), (503, "503") })
        {
            var error = await Assert.ThrowsAnyAsync<IOException>(() => Client(_ => new HttpResponseMessage((HttpStatusCode)code)).Validate());
            Assert.Contains(part, error.Message);
            Assert.DoesNotContain("geheim", error.ToString());
        }

        await Assert.ThrowsAnyAsync<IOException>(() => Client(_ => Json("<html>")).Validate());
        await Assert.ThrowsAnyAsync<IOException>(() => new NexusClient(() => null, new Answers(_ => Json("{}"))).Validate());
    }

    [Fact]
    public async Task Updates_folgen_der_Kette_des_Autors()
    {
        var files = await Client(_ => Json(FilesJson)).Files(7);
        var old = files.Find(NexusSource.FromFileName("Haupt-7-1-0-1700000000.zip")!)!;
        Assert.Equal(10, old.Id);
        Assert.Equal(12, files.UpdateFor(old)!.Id);
        Assert.Null(files.UpdateFor(files.Files[2]));
        // Ein Zusatz ist nicht veraltet, nur weil es eine neuere Hauptdatei gibt.
        Assert.Null(files.UpdateFor(files.Files[3]));
        Assert.Equal(12, (files with { Updates = new Dictionary<int, int>() }).UpdateFor(old)!.Id);
        Assert.Null((files with { Updates = new Dictionary<int, int> { [12] = 20, [20] = 12 } }).UpdateFor(files.Files[2]));
    }

    [Fact]
    public async Task Download_landet_im_Ordner_und_kennt_seine_Herkunft()
    {
        var zip = File.ReadAllBytes(Zip(_temp, "quelle.zip", ("textures/a.dds", Text("a"))));
        HttpRequestMessage? seen = null;
        var downloads = Downloads(request =>
        {
            seen = request;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zip) };
        });
        await downloads.Add(new NexusLink(7, 12, "k", 1));
        var item = downloads.Items.Single();
        Assert.Equal((DownloadState.Done, "Haupt", "2.0"), (item.State, item.Name, item.Version));
        Assert.Equal(Path.Combine(_temp, "downloads", "Haupt-7-2-0-1700000200.zip"), item.File);
        Assert.Equal(zip, File.ReadAllBytes(item.File!));
        // Der Schlüssel geht nur an die Schnittstelle, nie an den Download-Server.
        Assert.False(seen!.Headers.Contains("apikey"));

        var library = new ModLibrary(Path.Combine(_temp, "mods"));
        using var archive = ModArchive.Open(item.File!);
        var mod = library.Import(archive, ModAnalysis.Of(archive));
        var reopened = Downloads(_ => throw new HttpRequestException());
        Assert.Equal(12, reopened.SourceOf(mod)!.FileId);
        Assert.Single(reopened.Items);
        await reopened.Add(new NexusLink(7, 12, "k", 1));
        Assert.Equal(DownloadState.Done, reopened.Items.Single().State);
        reopened.Remove(reopened.Items.Single());
        Assert.True(File.Exists(item.File));

        var updates = new NexusUpdates(Client(_ => Json(FilesJson.Replace("\"new_file_id\":12}]", "\"new_file_id\":12},{\"old_file_id\":12,\"new_file_id\":20}]"))), reopened, Path.Combine(_temp, "updates.json"));
        Assert.Equal((1, 0), await updates.Check([mod]));
        Assert.Equal(20, updates.For(mod)!.FileId);
        Assert.Null(updates.For(mod with { Revision = 1 }));
    }

    [Theory]
    [InlineData("../../boese.zip")]
    [InlineData(@"C:\\Windows\\boese.zip")]
    public async Task Dateiname_fuehrt_nicht_aus_dem_Ordner(string name)
    {
        var downloads = Downloads(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1]) }, name);
        await downloads.Add(new NexusLink(7, 12, "k", 1));
        Assert.Equal(Path.Combine(_temp, "downloads", "boese.zip"), downloads.Items.Single().File);
    }

    [Fact]
    public async Task Fehler_und_Programme_hinterlassen_keine_Datei()
    {
        var broken = Downloads(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        await broken.Add(new NexusLink(7, 12, "k", 1));
        Assert.Equal(DownloadState.Failed, broken.Items.Single().State);
        Assert.Contains("404", broken.Items.Single().Problem);

        var program = Downloads(_ => throw new InvalidOperationException("darf nicht laden"), "setup.exe.");
        // Auch die Adresse nennt kein Archiv.
        program = new NexusDownloads(
            Client(request => Json(request.RequestUri!.AbsolutePath.EndsWith("download_link.json") ? """[{"URI":"https://cdn.example/setup.exe"}]""" : FileJson("setup.exe"))),
            Path.Combine(_temp, "downloads"), Path.Combine(_temp, "x.json"), new Answers(_ => throw new InvalidOperationException()));
        await program.Add(new NexusLink(7, 12, "k", 1));
        Assert.Contains("kein Mod-Archiv", program.Items.Single().Problem);

        var insecure = Client(_ => Json("""[{"URI":"http://cdn.example/a.zip"}]"""));
        await Assert.ThrowsAnyAsync<IOException>(() => insecure.DownloadAddress(new NexusLink(7, 12, null, null)));
        Assert.Empty(Directory.Exists(Path.Combine(_temp, "downloads")) ? Directory.GetFiles(Path.Combine(_temp, "downloads")) : []);
    }

    [Fact]
    public async Task Abbrechen_entfernt_den_Rest_und_erlaubt_einen_neuen_Versuch()
    {
        var pipe = new System.IO.Pipelines.Pipe();
        await pipe.Writer.WriteAsync(new byte[1000]);
        var first = true;
        var downloads = Downloads(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = first ? new StreamContent(pipe.Reader.AsStream()) : new ByteArrayContent([1, 2]),
        });
        var running = downloads.Add(new NexusLink(7, 12, "k", 1));
        while (!Directory.Exists(Path.Combine(_temp, "downloads")) || Directory.GetFiles(Path.Combine(_temp, "downloads")).Length == 0)
        {
            await Task.Delay(10);
        }

        Assert.True(downloads.IsBusy);
        downloads.Remove(downloads.Items.Single());
        first = false;
        await downloads.Add(new NexusLink(7, 12, "k", 1));
        await running;
        Assert.Equal(DownloadState.Done, downloads.Items.Single().State);
        Assert.Single(Directory.GetFiles(Path.Combine(_temp, "downloads")));
    }

    [Fact]
    public void Schluessel_liegt_verschluesselt_auf_der_Platte()
    {
        var file = Path.Combine(_temp, "nexus.key");
        new NexusAccount(file).Save("mein-schluessel");
        Assert.DoesNotContain("mein-schluessel", Encoding.UTF8.GetString(File.ReadAllBytes(file)));
        var account = new NexusAccount(file);
        Assert.Equal("mein-schluessel", account.Key);
        account.Forget();
        Assert.Null(account.Key);
        File.WriteAllText(file, "kaputt");
        Assert.Null(new NexusAccount(file).Key);
    }

    [Fact]
    public void Download_Knoepfe_gehen_an_das_vorige_Programm_zurueck()
    {
        const string vortex = "\"C:\\Program Files\\Vortex\\Vortex.exe\" \"-d\" \"%1\"";
        string? Command() => Registry.CurrentUser.OpenSubKey(_registry + @"\shell\open\command")?.GetValue("") as string;
        using (var key = Registry.CurrentUser.CreateSubKey(_registry + @"\shell\open\command"))
        {
            key.SetValue("", vortex);
        }

        var handler = new NexusHandler(@"C:\NordCore\NordCore.App.exe", _registry);
        Assert.Equal((false, "Vortex"), (handler.IsActive, handler.Other));
        handler.Activate();
        handler.Activate();
        Assert.Equal((true, "\"C:\\NordCore\\NordCore.App.exe\" \"%1\""), (handler.IsActive, Command()));
        handler.Deactivate();
        Assert.Equal(vortex, Command());
        handler.Deactivate();
        Assert.Equal(vortex, Command());
    }

    [Fact]
    public void Mod_Liste_wird_auf_einem_anderen_PC_zum_Profil()
    {
        ModManager Open(string pc)
        {
            var root = Path.Combine(_temp, pc);
            var data = Directory.CreateDirectory(Path.Combine(root, "game", "Data")).FullName;
            File.WriteAllText(Path.Combine(data, "Skyrim.esm"), "original");
            var ini = Directory.CreateDirectory(Path.Combine(root, "ini")).FullName;
            File.WriteAllText(Path.Combine(ini, "Skyrim.ini"), "");
            File.WriteAllText(Path.Combine(ini, "SkyrimPrefs.ini"), "");
            Directory.CreateDirectory(Path.Combine(root, "plugins"));
            return new ModManager(
                ProfileStore.Open(Path.Combine(root, "profiles"), ini, Path.Combine(root, "plugins")),
                new ModLibrary(Path.Combine(root, "mods")), new ModDeployer(Path.Combine(root, "game"), Path.Combine(root, "d.json"), Path.Combine(root, "r")));
        }

        static Mod Import(ModManager manager, string file)
        {
            using var archive = ModArchive.Open(file);
            return manager.Import(archive, ModAnalysis.Of(archive));
        }

        var a = Zip(_temp, "A-1-1-0-1700000000.zip", ("A.esp", Plugin(false, "Skyrim.esm")));
        var b = Zip(_temp, "B-2-1-0-1700000000.zip", ("B.esp", Plugin(false, "A.esp")));
        var c = Zip(_temp, "C.zip", ("textures/c.dds", Text("c")));
        var other = Zip(_temp, "Eigene.zip", ("E.esp", Plugin(false, "Skyrim.esm")));

        var sender = Open("eins");
        foreach (var file in new[] { c, a, b })
        {
            sender.SetEnabled(Import(sender, file), true);
        }

        sender.AddOwnRule(new OwnOrderRule("B.esp", "A.esp"));
        var shared = Path.Combine(_temp, "liste.nordcore");
        sender.Export(mod => NexusSource.FromFileName(mod.ArchiveName)).Save(shared);
        Assert.DoesNotContain(_temp.Replace(@"\", @"\\"), File.ReadAllText(shared));

        var list = SharedList.Load(shared);
        Assert.Equal([null, 1, 2], list.Mods.Select(mod => mod.NexusMod));
        var receiver = Open("zwei");
        receiver.SetEnabled(Import(receiver, other), true);
        Import(receiver, b);
        Import(receiver, c);
        Assert.Equal(["B"], receiver.CreateProfile("Von Freunden", list, _ => null).Select(name => name[..1]));
        Assert.Equal("Von Freunden", receiver.ProfileName);
        Assert.Equal(["C"], receiver.Mods.Where(entry => entry.Enabled).Select(entry => entry.Mod.Name));
        Assert.Equal(list.Rules, receiver.OwnRules);
        Assert.False(File.Exists(Path.Combine(_temp, "zwei", "game", "Data", "E.esp")));
        Assert.DoesNotContain("E.esp", File.ReadAllText(Path.Combine(_temp, "zwei", "plugins", "Plugins.txt")));

        Import(receiver, a);
        Assert.Empty(receiver.CreateProfile("Vollständig", list, _ => null));
        Assert.Equal(["A.esp", "B.esp"], receiver.Order.Plugins);
        Assert.Contains("E.esp", File.ReadAllText(Path.Combine(_temp, "zwei", "profiles", ReadVanilla(), "Plugins.txt")));

        string ReadVanilla() => Path.GetFileName(Directory.GetDirectories(Path.Combine(_temp, "zwei", "profiles"))
            .Single(folder => File.ReadAllText(Path.Combine(folder, "Plugins.txt")).Contains("E.esp")));
    }

    [Theory]
    [InlineData("kein json")]
    [InlineData("""{"Format":1,"Name":"x"}""")]
    [InlineData("""{"Format":1,"Name":"x","Mods":[null],"Rules":[]}""")]
    [InlineData("""{"Format":2,"Name":"x","Mods":[],"Rules":[]}""")]
    public void Kaputte_Mod_Liste_wird_abgelehnt(string text)
    {
        var file = Path.Combine(_temp, "x.nordcore");
        File.WriteAllText(file, text);
        Assert.Throws<InvalidDataException>(() => SharedList.Load(file));
    }
}
