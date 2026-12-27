using System.Net;
using System.Security.Cryptography;
using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class PandoraToolTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;

    private string Root => Path.Combine(_temp, "tool");

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private sealed class Answer(HttpStatusCode status, byte[] content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(content) });
    }

    private PandoraTool Tool(byte[] content, string? hash = null, HttpStatusCode status = HttpStatusCode.OK) =>
        new(Root, hash ?? Convert.ToHexString(SHA256.HashData(content)), () => new Answer(status, content));

    [Fact]
    public async Task Laedt_prueft_und_entpackt()
    {
        var zip = File.ReadAllBytes(Zip(_temp, "p.zip", ("Pandora Behaviour Engine+.exe", Text("x")), ("Pandora_Engine/a.txt", Text("a")), ("gross.pdb", Text("p"))));
        var tool = Tool(zip);
        Assert.False(tool.IsInstalled);
        await tool.Install();
        Assert.True(tool.IsInstalled);
        var folder = Assert.Single(Directory.GetDirectories(Root));
        Assert.Equal(2, Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task Falsche_Datei_wird_verworfen()
    {
        var tool = Tool(Zipped(), new string('0', 64));
        await Assert.ThrowsAsync<InvalidDataException>(() => tool.Install());
        Assert.False(tool.IsInstalled);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Root));
    }

    [Fact]
    public async Task Fehlgeschlagener_Download_laesst_nichts_zurueck()
    {
        var tool = Tool([], null, HttpStatusCode.NotFound);
        await Assert.ThrowsAsync<IOException>(() => tool.Install());
        Assert.Empty(Directory.EnumerateFileSystemEntries(Root));
    }

    private byte[] Zipped() => File.ReadAllBytes(Zip(_temp, "p.zip", ("Pandora Behaviour Engine+.exe", Text("x"))));

    [Fact]
    public void Verstecktes_Programm_liefert_seinen_Rueckgabewert() =>
        Assert.Equal(1, HiddenProcess.Run(SystemProgram("where.exe"), ["/Q", "gibt-es-nicht-nordcore"], _temp, TimeSpan.FromSeconds(20)));

    [Fact]
    public void Haengendes_Programm_wird_beendet() => Assert.Throws<TimeoutException>(() =>
        HiddenProcess.Run(SystemProgram("ping.exe"), ["-n", "30", "127.0.0.1"], _temp, TimeSpan.FromMilliseconds(300)));

    private static string SystemProgram(string name) => Path.Combine(Environment.SystemDirectory, name);
}
