using System.Runtime.InteropServices;
using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class ScriptRuntimeTests : IDisposable
{
    private const string Dll = "SKSE/Plugins/NordCore.dll";
    private static readonly DateTime Start = new(2020, 12, 28, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Version Supported = new(1, 7, 104, 0);

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;
    private readonly string _data;
    private readonly string _skse;

    public ScriptRuntimeTests()
    {
        _data = Directory.CreateDirectory(Path.Combine(_temp, "game", "Data")).FullName;
        _skse = Directory.CreateDirectory(Path.Combine(_temp, "ini", "SKSE")).FullName;
        File.WriteAllText(Path.Combine(_temp, "ini", "Skyrim.ini"), "");
        File.WriteAllText(Path.Combine(_temp, "ini", "SkyrimPrefs.ini"), "");
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private ModManager Manager(Version game, ScriptRuntime? runtime = null) => new(
        ProfileStore.Open(Path.Combine(_temp, "profiles"), Path.Combine(_temp, "ini"), Path.Combine(_temp, "plugins")),
        new ModLibrary(Path.Combine(_temp, "mods")),
        new ModDeployer(Path.Combine(_temp, "game"), Path.Combine(_temp, "deployed.json"), Path.Combine(_temp, "replaced")),
        game, runtime: runtime ?? ScriptRuntime.Shipped);

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(file, "..", "..", ".."));

    private static Mod AddExample(ModManager manager, string example = "BountyHunter")
    {
        using var archive = ModArchive.Open(Path.Combine(Root(), "examples", example + ".skmod"));
        var analysis = ModAnalysis.Of(archive);
        Assert.Null(analysis.Problem);
        Assert.Empty(analysis.Skipped);
        var mod = manager.Import(archive, analysis);
        manager.SetEnabled(mod, true);
        return mod;
    }

    private string Deployed(string file) => Path.Combine(_data, file);

    [Fact]
    public void Mitgelieferter_Spielteil_passt_ab_der_unterstuetzten_Version()
    {
        Assert.True(ScriptRuntime.Shipped.Fits(Supported));
        Assert.True(ScriptRuntime.Shipped.Fits(new Version(1, 7, 120, 0)));
        Assert.False(ScriptRuntime.Shipped.Fits(new Version(1, 6, 1170, 0)));
        Assert.False(ScriptRuntime.Shipped.Fits(new Version(1, 5, 97, 0)));
        Assert.False(new ScriptRuntime(Path.Combine(_temp, "fehlt.dll")).Fits(Supported));
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.U1)]
    private delegate bool Load(IntPtr skse);

    [Fact]
    public void Mitgelieferter_Spielteil_laesst_sich_laden_und_lehnt_andere_Spiele_ab()
    {
        var library = NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, "runtime", ScriptRuntime.FileName));
        var load = Marshal.GetDelegateForFunctionPointer<Load>(NativeLibrary.GetExport(library, "SKSEPlugin_Load"));
        Assert.False(load(IntPtr.Zero));
        var other = Marshal.AllocHGlobal(64);
        Marshal.Copy(new byte[64], 0, other, 64);
        Marshal.WriteInt32(other, 4, 0x01064920);
        Assert.False(load(other));
        Marshal.FreeHGlobal(other);
    }

    [Theory]
    [InlineData("BountyHunter")]
    [InlineData("GodMode")]
    [InlineData("ApiCheck")]
    [InlineData("FrostForge")]
    [InlineData("CrystalWorkshop")]
    public void Beispiel_im_Archiv_entspricht_dem_Ordner(string example)
    {
        using var archive = ModArchive.Open(Path.Combine(Root(), "examples", example + ".skmod"));
        var folder = Path.Combine(Root(), "examples", example);
        Assert.Equal(Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/')).Order(),
            archive.Files.Select(file => file.Path).Order());
        foreach (var file in archive.Files)
        {
            if (Path.GetExtension(file.Path) is ".esp" or ".png")
            {
                Assert.Equal(File.ReadAllBytes(Path.Combine(folder, file.Path)), archive.Read(file.Path));
                continue;
            }

            Assert.Equal(File.ReadAllText(Path.Combine(folder, file.Path)).ReplaceLineEndings(), System.Text.Encoding.UTF8.GetString(archive.Read(file.Path)).ReplaceLineEndings());
        }
    }

    [Fact]
    public void Spielteil_kommt_und_geht_mit_der_letzten_Skript_Mod()
    {
        var manager = Manager(Supported);
        using (var archive = ModArchive.Open(Zip(_temp, "ohne.zip", ("textures/a.dds", Text("a")))))
        {
            manager.SetEnabled(manager.Import(archive, ModAnalysis.Of(archive)), true);
        }

        Assert.False(File.Exists(Deployed(Dll)));
        var mod = AddExample(manager);
        Assert.True(File.Exists(Deployed(Dll)));
        Assert.True(File.Exists(Deployed("NordCore/Mods/bounty-hunter/main.lua")));
        manager.SetEnabled(mod, false);
        Assert.False(File.Exists(Deployed(Dll)));
        Assert.True(File.Exists(Deployed("textures/a.dds")));
    }

    [Fact]
    public void Skripte_brauchen_kein_SKSE()
    {
        var manager = Manager(Supported);
        Assert.Null(manager.RuntimeToStart);
        var mod = AddExample(manager);
        Assert.False(mod.NeedsSkse);
        Assert.Empty(manager.ModsWithProblems());
        Assert.Equal(Path.GetFullPath(Deployed(Dll)), manager.RuntimeToStart);
        var report = manager.EndPlay(Start, Start.AddMinutes(5), _skse);
        Assert.Contains(report.Findings, finding => finding.IsProblem && finding.Text.Contains("mit NordCore startest"));

        // Mit SKSE bringt es den Spielteil selbst ins Spiel.
        using (var archive = ModArchive.Open(Zip(_temp, "skse64_2_03_01.zip", ("skse64_2_03_01/skse64_loader.exe", Text("a")), ("skse64_2_03_01/skse64_1_7_104.dll", Text("b")))))
        {
            manager.SetEnabled(manager.Import(archive, ModAnalysis.Of(archive)), true);
        }

        Assert.NotNull(manager.ActiveSkse);
        Assert.Null(manager.RuntimeToStart);
        manager.SetEnabled(mod, false);
        Assert.Null(manager.RuntimeToStart);
    }

    [Fact]
    public void Goettermodus_bringt_Skript_und_Plugin_mit()
    {
        var manager = Manager(Supported);
        File.WriteAllBytes(Deployed("Skyrim.esm"), Plugin(master: true));
        var mod = AddExample(manager, "GodMode");
        Assert.Equal("Göttermodus", mod.Name);
        Assert.True(File.Exists(Deployed("GodMode.esp")));
        Assert.True(File.Exists(Deployed("NordCore/Mods/god-mode/main.lua")));
        Assert.Contains("*GodMode.esp", File.ReadAllLines(Path.Combine(_temp, "plugins", "Plugins.txt")));
        manager.SetEnabled(mod, false);
        Assert.False(File.Exists(Deployed("GodMode.esp")));
    }

    [Fact]
    public void Neue_Ausgabe_ersetzt_den_eingesetzten_Spielteil()
    {
        AddExample(Manager(Supported));
        // Angehängte Bytes ändern an einer DLL nichts.
        var next = Path.Combine(_temp, "next.dll");
        File.WriteAllBytes(next, [.. File.ReadAllBytes(Deployed(Dll)), 1, 2, 3]);
        Manager(Supported, new ScriptRuntime(next)).Sync();
        Assert.Equal(File.ReadAllBytes(next), File.ReadAllBytes(Deployed(Dll)));
    }

    [Fact]
    public void In_anderen_Versionen_bleibt_der_Spielteil_weg_und_die_Mod_ist_markiert()
    {
        var manager = Manager(new Version(1, 6, 1170, 0));
        var mod = AddExample(manager);
        Assert.False(manager.CanRunScripts);
        Assert.False(File.Exists(Deployed(Dll)));
        Assert.Contains(mod.Id, manager.ModsWithProblems());
    }

    private PlayReport Report(ModManager manager, string? status, DateTime? written = null)
    {
        WriteAt("skse64.log", "SKSE64 runtime: initialize (version = 2.3.1 01070680 01DD0000)\n", Start.AddMinutes(1));
        if (status is not null)
        {
            WriteAt("NordCore.json", status, written ?? Start.AddMinutes(1));
        }

        return manager.EndPlay(Start, Start.AddMinutes(5), _skse);
    }

    private void WriteAt(string name, string content, DateTime time)
    {
        File.WriteAllText(Path.Combine(_skse, name), content);
        File.SetLastWriteTimeUtc(Path.Combine(_skse, name), time);
    }

    [Fact]
    public void Bericht_nennt_Fehler_und_laufende_Skripte()
    {
        var manager = Manager(Supported);
        var mod = AddExample(manager);
        var report = Report(manager, """
            { "version": "0.1.0", "problem": null, "mods": [
              { "id": "bounty-hunter", "name": "Bounty Hunter", "version": "1.0", "state": "failed", "error": "main.lua:3: Hoppla" },
              { "id": "b", "name": "B", "version": "", "state": "running", "error": null } ] }
            """);
        Assert.Contains(report.Findings, finding => finding.IsProblem && finding.ModId == mod.Id && finding.Text.EndsWith("main.lua:3: Hoppla"));
        Assert.Contains(report.Findings, finding => !finding.IsProblem && finding.Text == "Skripte ohne Fehler: „B“.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("alt")]
    [InlineData("kaputt")]
    public void Bericht_meldet_einen_stummen_Spielteil(string? kind)
    {
        var manager = Manager(Supported);
        var mod = AddExample(manager);
        var report = Report(manager, kind == "kaputt" ? "{" : kind is null ? null : """{ "mods": [] }""", kind == "alt" ? Start.AddDays(-1) : null);
        Assert.Contains(report.Findings, finding => finding.Text.Contains("nicht gemeldet"));

        manager.SetEnabled(mod, false);
        Assert.DoesNotContain(Report(manager, null).Findings, finding => finding.Text.Contains("nicht gemeldet"));
    }
}
