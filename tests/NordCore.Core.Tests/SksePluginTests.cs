using System.Buffers.Binary;
using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class SksePluginTests : IDisposable
{
    private const uint Old = 1700000000; // November 2023
    private const uint New = 1790000000; // September 2026

    private static readonly Version Game = new(1, 7, 104, 0);
    private static readonly Version Se = new(1, 5, 97, 0);

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    /// <summary>Baut die kleinste DLL, die SKSEs Angaben enthält.</summary>
    private static byte[] Dll(
        uint flags = 0, uint flagsEx = 0, uint built = New, uint[]? games = null, string name = "Test", string[]? exports = null, string text = "", ushort machine = 0x8664)
    {
        exports ??= ["SKSEPlugin_Load", "SKSEPlugin_Version"];
        const int raw = 0x200, rva = 0x1000, size = 0x1000;
        var dll = new byte[raw + size];
        void U16(int at, int value) => BinaryPrimitives.WriteUInt16LittleEndian(dll.AsSpan(at), (ushort)value);
        void U32(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(dll.AsSpan(at), value);
        void Put(int at, string value) => Text(value).CopyTo(dll, at);

        Put(0, "MZ");
        U32(0x3C, 0x40);
        Put(0x40, "PE");
        U16(0x44, machine);
        U16(0x46, 1);
        U32(0x48, built);
        U16(0x54, 240);
        U16(0x56, 0x2022);
        const int optional = 0x58;
        U16(optional, 0x20B);
        U32(optional + 32, 0x1000);
        U32(optional + 36, 0x200);
        U32(optional + 56, 0x3000);
        U32(optional + 60, raw);
        U32(optional + 108, 16);
        U32(optional + 112, rva);
        U32(optional + 116, 0x200);
        const int section = optional + 240;
        Put(section, ".rdata");
        U32(section + 8, size);
        U32(section + 12, rva);
        U32(section + 16, size);
        U32(section + 20, raw);

        U32(raw + 20, (uint)exports.Length);
        U32(raw + 24, (uint)exports.Length);
        U32(raw + 28, rva + 0x40);
        U32(raw + 32, rva + 0x60);
        U32(raw + 36, rva + 0x80);
        for (var i = 0; i < exports.Length; i++)
        {
            U32(raw + 0x40 + (i * 4), rva + 0x400);
            U32(raw + 0x60 + (i * 4), (uint)(rva + 0x100 + (i * 0x40)));
            U16(raw + 0x80 + (i * 2), i);
            Put(raw + 0x100 + (i * 0x40), exports[i]);
        }

        U32(raw + 0x400, 1);
        Put(raw + 0x400 + 8, name);
        U32(raw + 0x400 + 772, flagsEx);
        U32(raw + 0x400 + 776, flags);
        foreach (var (i, game) in (games ?? []).Index())
        {
            U32(raw + 0x400 + 780 + (i * 4), game);
        }

        Put(raw + 0xA00, text);
        return dll;
    }

    private SksePlugin? Read(byte[] dll)
    {
        var file = Path.Combine(_temp, "Test.dll");
        File.WriteAllBytes(file, dll);
        return SksePlugin.Read(file);
    }

    [Theory]
    [InlineData(5, 2, Old, true)] // kennt das neue Format der Address Library
    [InlineData(1, 3, Old, true)] // benutzt keine Spielstrukturen
    [InlineData(5, 0, New, true)] // neu genug gebaut
    [InlineData(5, 0, Old, false)] // versteht das neue Format nicht
    [InlineData(1, 2, New, false)] // nur für Spiele vor 1.6.629
    [InlineData(6, 0, Old, true)] // sucht selbst nach Signaturen
    [InlineData(8, 0, New, false)] // unbekannte Angabe
    [InlineData(0, 0, New, false)] // nennt keine Spielversion
    public void Angaben_werden_wie_in_SKSE_ausgewertet(uint flags, uint flagsEx, uint built, bool fits)
    {
        var plugin = Read(Dll(flags, flagsEx, built))!;
        Assert.Equal(fits, plugin.Fits(Game));
        Assert.Equal((flags & 1) != 0, plugin.NeedsAddressLibrary);
    }

    [Fact]
    public void Genannte_Spielversionen_gelten_genau()
    {
        var plugin = Read(Dll(games: [0x01064920, 0x01070680]))!;
        Assert.True(plugin.Fits(Game));
        Assert.True(plugin.Fits(new Version(1, 6, 1170, 0)));
        Assert.False(plugin.Fits(new Version(1, 7, 99, 0)));
        Assert.True(Read(Dll(flags: 5, built: Old, games: [0x01070680]))!.Fits(Game));
        Assert.True(Read(Dll(flags: 5, built: Old))!.Fits(new Version(1, 6, 1170, 0)));
    }

    [Fact]
    public void Alte_Erweiterungen_laufen_nur_in_der_SE()
    {
        var plugin = Read(Dll(exports: ["SKSEPlugin_Load", "SKSEPlugin_Query"], text: "Data/SKSE/Plugins/version-{}.bin"))!;
        Assert.True(plugin.Fits(Se));
        Assert.False(plugin.Fits(Game));
        Assert.True(plugin.NeedsAddressLibrary);
        Assert.False(Read(Dll(flags: 5))!.Fits(Se));
        Assert.False(Read(Dll(flags: 5, machine: 0x14C))!.Fits(Game));
    }

    [Fact]
    public void Andere_und_kaputte_DLLs_stoeren_nicht()
    {
        Assert.Null(Read(Text("keine DLL")));
        Assert.Null(Read([]));
        Assert.Null(Read(Dll(exports: ["Etwas"])));
        var dll = Dll(flags: 5);
        for (var length = 0; length < dll.Length; length += 61)
        {
            Read(dll[..length]);
        }

        var random = new Random(1);
        for (var i = 0; i < 200; i++)
        {
            var broken = dll.ToArray();
            random.NextBytes(broken.AsSpan(random.Next(0x600), 4));
            Read(broken);
        }
    }

    private ModManager Open(Version game)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_temp, "game", "Data")).Parent!.FullName;
        var ini = Directory.CreateDirectory(Path.Combine(_temp, "ini")).FullName;
        File.WriteAllText(Path.Combine(ini, "Skyrim.ini"), "");
        File.WriteAllText(Path.Combine(ini, "SkyrimPrefs.ini"), "");
        return new ModManager(
            ProfileStore.Open(Path.Combine(_temp, "profiles"), ini, Path.Combine(_temp, "plugins")),
            new ModLibrary(Path.Combine(_temp, "mods")),
            new ModDeployer(folder, Path.Combine(_temp, "deployed.json"), Path.Combine(_temp, "replaced")), game);
    }

    private static Mod Import(ModManager manager, string file)
    {
        using var archive = ModArchive.Open(file);
        return manager.Import(archive, ModAnalysis.Of(archive));
    }

    [Fact]
    public void Address_Library_ist_ein_Werkzeug_und_wird_vermisst_wenn_eine_Mod_sie_braucht()
    {
        var manager = Open(Game);
        Assert.Empty(manager.MissingAddressLibrary);
        var mod = Import(manager, Zip(_temp, "Mod.zip", ("SKSE/Plugins/Test.dll", Dll(flags: 5)), ("SKSE/Plugins/Test/hilfe.dll", Text("x"))));
        Assert.Empty(manager.MissingAddressLibrary);
        manager.SetEnabled(mod, true);
        Assert.Equal([mod], manager.MissingAddressLibrary);
        Assert.Empty(manager.UnfittingPluginsOf(mod));

        var old = Import(manager, Zip(_temp, "All in one alt.zip", ("SKSE/Plugins/versionlib-1-6-1170-0.bin", Text("a")), ("SKSE/Plugins/versionlib-1-6-1170-0-1.bin", Text("a"))));
        Assert.True(old.IsTool && old.IsAddressLibrary && !mod.IsTool);
        manager.SetEnabled(old, true);
        Assert.Null(manager.FittingAddressLibrary);
        Assert.Equal([mod], manager.MissingAddressLibrary);

        var fitting = Import(manager, Zip(_temp, "All in one.zip", ("SKSE/Plugins/versionlib-1-7-104-0.bin", Text("b"))));
        manager.SetEnabled(fitting, true);
        Assert.Equal(fitting.Id, manager.FittingAddressLibrary?.Id);
        Assert.Empty(manager.MissingAddressLibrary);
        Assert.DoesNotContain(manager.Mods, entry => entry.Enabled && entry.Mod.Id == old.Id);
        Assert.Throws<InvalidDataException>(() =>
        {
            using var archive = ModArchive.Open(Path.Combine(_temp, "Mod.zip"));
            manager.Reinstall(fitting, archive, ModAnalysis.Of(archive));
        });
    }

    [Fact]
    public void Eine_unpassende_Erweiterung_wird_genannt()
    {
        var manager = Open(Game);
        var mod = Import(manager, Zip(_temp, "Alt.zip", ("SKSE/Plugins/Alt.dll", Dll(flags: 5, built: Old))));
        Assert.Equal(["Alt.dll"], manager.UnfittingPluginsOf(mod));
        manager.SetEnabled(mod, true);
        Assert.Empty(manager.MissingAddressLibrary);
    }

    [Fact]
    public void Eine_unpassende_Erweiterung_kommt_nicht_ins_Spiel()
    {
        string InGame(string file) => Path.Combine(_temp, "game", "Data", "SKSE", "Plugins", file);
        var manager = Open(Game);
        var fitting = Import(manager, Zip(_temp, "Neu.zip", ("SKSE/Plugins/Test.dll", Dll(flags: 5))));
        var mod = Import(manager, Zip(_temp, "Alt.zip",
            ("SKSE/Plugins/Test.dll", Dll(flags: 5, built: Old)), ("SKSE/Plugins/Alt.dll", Dll(flags: 5, built: Old)),
            ("SKSE/Plugins/Alt.ini", Text("i")), ("SKSE/Plugins/fremd.dll", Text("keine Erweiterung")), ("Alt.esp", Plugin(false))));
        manager.SetEnabled(fitting, true);
        manager.SetEnabled(mod, true);
        Assert.False(File.Exists(InGame("Alt.dll")));
        Assert.True(File.Exists(InGame("Alt.ini")) && File.Exists(InGame("fremd.dll")));
        // Die passende Fassung einer anderen Mod wird nicht verdrängt.
        Assert.Equal(Dll(flags: 5), File.ReadAllBytes(InGame("Test.dll")));
        Assert.Equal([mod], manager.ModsWithUnfittingPlugins);

        var skse = Directory.CreateDirectory(Path.Combine(_temp, "log")).FullName;
        var start = DateTime.UtcNow.AddMinutes(-5);
        File.WriteAllText(Path.Combine(skse, "skse64.log"), "init complete\n");
        var report = manager.EndPlay(start, start.AddMinutes(5), skse);
        Assert.Contains(report.Findings, finding => finding.ModId == mod.Id && finding.IsProblem && finding.Text.Contains("Alt.dll"));

        // Nach einem Wechsel der Spielversion kommt sie beim nächsten Abgleich von selbst dazu und wieder heraus.
        Open(new Version(1, 6, 1170, 0)).Sync();
        Assert.True(File.Exists(InGame("Alt.dll")));
        Open(Game).Sync();
        Assert.False(File.Exists(InGame("Alt.dll")));
    }

    [Fact]
    public void Eine_unpassende_Erweiterung_faellt_schon_vor_dem_Import_auf()
    {
        var manager = Open(Game);
        using var archive = ModArchive.Open(Zip(_temp, "Alt.zip",
            ("Mod/SKSE/Plugins/Alt.dll", Dll(flags: 5, built: Old)), ("Mod/SKSE/Plugins/Neu.dll", Dll(flags: 5)), ("Mod/SKSE/Plugins/Alt/hilfe.dll", Dll(flags: 5, built: Old))));
        var analysis = ModAnalysis.Of(archive);
        Assert.Equal(["Alt.dll"], manager.UnfittingPluginsIn(archive, analysis)!);
        Assert.Empty(Open(new Version(1, 6, 1170, 0)).UnfittingPluginsIn(archive, analysis)!);
        using var unpacked = manager.Unpack(archive);
        Assert.Equal(["Alt.dll"], manager.UnfittingPluginsIn(unpacked, analysis));
        Assert.Empty(manager.Mods);
    }

    [Fact]
    public void Download_der_Address_Library_wird_nur_passend_erkannt()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_temp, "downloads")).FullName;
        var downloads = AddressLibrary.Downloads(folder, Game);
        Zip(folder, "All in one-32444-11.zip", ("SKSE/Plugins/versionlib-1-6-1170-0.bin", Text("a")));
        Assert.Null(downloads.Find());
        var file = Zip(folder, "All in one-32444-13.zip", ("SKSE/Plugins/versionlib-1-7-104-0.bin", Text("b")));
        Assert.Equal(file, downloads.Find());
        Assert.Equal("skse/plugins/version-1-5-97-0.bin", AddressLibrary.FileFor(Se));
    }
}
