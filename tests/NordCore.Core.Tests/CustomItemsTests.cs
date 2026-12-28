using System.Buffers.Binary;
using System.Text;
using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class CustomItemsTests : IDisposable
{
    private const string Manifest = """{ "skmod": 1, "id": "frost", "name": "Frost" }""";
    private const string Sword = """{ "id": "MySword", "name": "Größe", "like": "IronSword" }""";

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private static byte[] Field(string type, params byte[] data) => [.. Encoding.ASCII.GetBytes(type), .. BitConverter.GetBytes((ushort)data.Length), .. data];

    private static byte[] Record(string kind, uint id, string name, params byte[][] fields)
    {
        byte[] data = [.. Field("EDID", [.. Encoding.ASCII.GetBytes(name), 0]), .. fields.SelectMany(field => field)];
        return [.. Encoding.ASCII.GetBytes(kind), .. BitConverter.GetBytes(data.Length), .. new byte[4], .. BitConverter.GetBytes(id), .. new byte[4], 44, 0, 0, 0, .. data];
    }

    private static byte[] Group(string kind, params byte[][] records) =>
        [.. "GRUP"u8, .. BitConverter.GetBytes(24 + records.Sum(record => record.Length)), .. Encoding.ASCII.GetBytes(kind), .. new byte[12], .. records.SelectMany(record => record)];

    /// <summary>Eine kleine Skyrim.esm mit demselben Aufbau wie die echte.</summary>
    internal static byte[] FakeGame()
    {
        byte[] text = [1, 2, 3, 4];
        byte[] Enchantment(byte cast) => [.. new byte[8], cast, .. new byte[27]];
        return [.. Plugin(true),
            .. Group("CELL", [1, 2, 3]),
            .. Group("KYWD", Record("KYWD", 0x88105, "CraftingSmithingForge"), Record("KYWD", 0x88108, "CraftingSmithingSharpeningWheel")),
            .. Group("ENCH", Record("ENCH", 0x45C36, "EnchFrost", Field("ENIT", Enchantment(1))), Record("ENCH", 0x49509, "EnchHealth", Field("ENIT", Enchantment(0)))),
            .. Group("MISC", Record("MISC", 0x5ACE4, "IngotIron", Field("FULL", text), Field("DATA", new byte[8]))),
            .. Group("WEAP", Record("WEAP", 0x12EB7, "IronSword", Field("VMAD", 9), Field("FULL", text), Field("MODL", 65, 0), Field("ETYP", 1, 0, 0, 0), Field("DESC", text),
                Field("DATA", new byte[10]), Field("DNAM", new byte[100]), Field("CNAM", 1, 0, 0, 0))),
            .. Group("ALCH", Record("ALCH", 0x3EADD, "Potion", Field("FULL", text), Field("DATA", new byte[4]), Field("ENIT", new byte[20]), Field("EFID", text), Field("EFIT", new byte[12]))),
            .. Group("COBJ", Record("COBJ", 0xADB77, "TemperWeaponIronSword", Field("CTDA", new byte[32])))];
    }

    private GameRecords Game()
    {
        var file = Path.Combine(_temp, GameRecords.FileName);
        File.WriteAllBytes(file, FakeGame());
        return new GameRecords(file);
    }

    private static byte[] Build(GameRecords game, string json) => CustomItems.Build(Text(json), game, new ItemLooks("frost", "", game, new GameArchives("")));

    /// <summary>Liest ein gebautes Plugin unabhängig vom Schreiber und prüft dabei alle Längen und Zählungen.</summary>
    internal static Dictionary<string, GameRecord> ReadBuilt(byte[] plugin)
    {
        int Int(int offset) => BinaryPrimitives.ReadInt32LittleEndian(plugin.AsSpan(offset));
        string Kind(int offset) => Encoding.ASCII.GetString(plugin, offset, 4);
        Assert.Equal("TES4", Kind(0));
        Assert.Equal(0x200, Int(8));
        var records = new Dictionary<string, GameRecord>();
        var count = 0;
        var ids = new HashSet<uint>();
        var offset = 24 + Int(4);
        while (offset < plugin.Length)
        {
            Assert.Equal("GRUP", Kind(offset));
            var (end, kind) = (offset + Int(offset + 4), Kind(offset + 8));
            offset += 24;
            count++;
            while (offset < end)
            {
                Assert.Equal(kind, Kind(offset));
                var id = (uint)Int(offset + 12);
                Assert.InRange(id, 0x0100_0800u, 0x0100_0FFFu);
                Assert.True(ids.Add(id));
                var record = new GameRecord(kind, id, BinaryPrimitives.ReadUInt16LittleEndian(plugin.AsSpan(offset + 20)), "", plugin.AsSpan(offset + 24, Int(offset + 4)).ToArray());
                var name = record.Fields()[0];
                Assert.Equal("EDID", name.Type);
                records[Encoding.ASCII.GetString(name.Data).TrimEnd('\0')] = record;
                offset += 24 + Int(offset + 4);
                count++;
            }

            Assert.Equal(end, offset);
        }

        Assert.Equal(count, Int(24 + 6 + 4));
        return records;
    }

    private static byte[] Data(GameRecord record, string type) => Assert.Single(record.Fields(), field => field.Type == type).Data;

    private static float Real(byte[] data, int offset) => BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(offset));

    [Fact]
    public void Waffe_uebernimmt_die_Vorlage_und_aendert_nur_das_Genannte()
    {
        var built = ReadBuilt(Build(Game(), """
            [ { "id": "MySword", "name": "Größe", "like": "ironsword", "damage": 25, "value": 500, "weight": 9.5, "speed": 1.5, "description": "Kalt.",
                "enchantment": "EnchFrost", "recipe": { "at": "forge", "needs": { "IngotIron": 2, "MyPart": 1 }, "count": 3 }, "improve": { "IngotIron": 1 } },
              { "id": "MyPart", "name": "Teil", "like": "IngotIron" } ]
            """));
        var sword = built["MySword"];
        Assert.Equal(["EDID", "FULL", "MODL", "EITM", "EAMT", "ETYP", "DESC", "DATA", "DNAM"], sword.Fields().Select(field => field.Type));
        Assert.Equal("Größe\0", Encoding.UTF8.GetString(Data(sword, "FULL")));
        Assert.Equal("Kalt.\0", Encoding.UTF8.GetString(Data(sword, "DESC")));
        var data = Data(sword, "DATA");
        Assert.Equal((500, 9.5f, 25), (BitConverter.ToInt32(data), Real(data, 4), BitConverter.ToUInt16(data, 8)));
        Assert.Equal((1.5f, 0f), (Real(Data(sword, "DNAM"), 4), Real(Data(sword, "DNAM"), 8)));
        Assert.Equal((0x45C36u, (ushort)1000), (BitConverter.ToUInt32(Data(sword, "EITM")), BitConverter.ToUInt16(Data(sword, "EAMT"))));

        var recipe = built["MySword_Recipe"];
        Assert.Equal(["EDID", "COCT", "CNTO", "CNTO", "CNAM", "BNAM", "NAM1"], recipe.Fields().Select(field => field.Type));
        Assert.Equal([(0x5ACE4u, 2), (built["MyPart"].Id, 1)], recipe.Fields().Where(field => field.Type == "CNTO")
            .Select(field => (BitConverter.ToUInt32(field.Data), BitConverter.ToInt32(field.Data, 4))));
        Assert.Equal((sword.Id, 0x88105u, (ushort)3), (BitConverter.ToUInt32(Data(recipe, "CNAM")), BitConverter.ToUInt32(Data(recipe, "BNAM")), BitConverter.ToUInt16(Data(recipe, "NAM1"))));
        Assert.Equal(["EDID", "COCT", "CNTO", "CTDA", "CNAM", "BNAM", "NAM1"], built["MySword_Improve"].Fields().Select(field => field.Type));
    }

    [Fact]
    public void Trank_behaelt_seinen_eigenen_Preis()
    {
        var potion = ReadBuilt(Build(Game(), """[ { "id": "MyPotion", "name": "Trank", "like": "Potion", "value": 35, "strength": 60, "duration": 5 } ]"""))["MyPotion"];
        Assert.Equal((35, 1), (BitConverter.ToInt32(Data(potion, "ENIT")), BitConverter.ToInt32(Data(potion, "ENIT"), 4)));
        Assert.Equal((60f, 5), (Real(Data(potion, "EFIT"), 0), BitConverter.ToInt32(Data(potion, "EFIT"), 8)));
    }

    [Fact]
    public void Nummern_bleiben_wenn_die_Liste_waechst()
    {
        var game = Game();
        string List(int count) => "[" + string.Join(",", Enumerable.Range(0, count).Select(index => $$"""{ "id": "Item{{index}}", "name": "x", "like": "IronSword" }""")) + "]";
        var few = ReadBuilt(Build(game, List(300)));
        var many = ReadBuilt(Build(game, List(2048)));
        Assert.Equal(2048, many.Count);
        Assert.All(few, item => Assert.Equal(item.Value.Id, many[item.Key].Id));
        Assert.Contains("zu groß", Assert.Throws<InvalidDataException>(() => Build(game, List(2049))).Message);
    }

    [Fact]
    public void Lange_Texte_passen_in_ein_Feld()
    {
        var text = new string('x', 70_000);
        var sword = ReadBuilt(Build(Game(), Text2(text)))["MySword"];
        Assert.Equal(70_001, Data(sword, "DESC").Length);

        static string Text2(string text) => $$"""[ { "id": "MySword", "name": "x", "like": "IronSword", "description": "{{text}}" } ]""";
    }

    [Theory]
    [InlineData("{}", "muss eine Liste sein")]
    [InlineData("[\n{ \"id\": \"A1\"\n \"name\": \"x\" } ]", "Zeile 3")]
    [InlineData("""[ { "name": "x", "like": "IronSword" } ]""", "„Nummer 1“: Die Angabe „id“ fehlt")]
    [InlineData("""[ { "id": "Größe", "name": "x", "like": "IronSword" } ]""", "ohne Umlaute")]
    [InlineData("""[ { "id": "Aa", "name": "x", "like": "IronSword" }, { "id": "AA", "name": "x", "like": "IronSword" } ]""", "zweimal")]
    [InlineData("""[ { "id": "Aa", "name": "x", "like": "IronSword", "damage": "5" } ]""", "ohne Anführungszeichen")]
    [InlineData("""[ { "id": "Aa", "name": "x", "like": "IronSword", "dammage": 5 } ]""", "„dammage“ gibt es nicht")]
    public void Schreibfehler_fallen_schon_vor_dem_Import_auf(string json, string expected)
    {
        using var archive = ModArchive.Open(Zip(_temp, "a.skmod", ("mod.json", Text(Manifest)), ("items.json", Text(json))));
        Assert.Contains(expected, ModAnalysis.Of(archive).Problem);
    }

    [Theory]
    [InlineData(""" "like": "IronSwrod" """, "Meintest du „IronSword“?")]
    [InlineData(""" "like": "EnchFrost" """, "taugt nicht als Vorlage")]
    [InlineData(""" "like": "IronSword", "armor": 5 """, "„armor“ passt nicht")]
    [InlineData(""" "like": "IronSword", "damage": -1 """, "zwischen 0 und")]
    [InlineData(""" "like": "IronSword", "damage": 1.5 """, "ganze Zahl")]
    [InlineData(""" "like": "IronSword", "enchantment": "EnchHealth" """, "für Rüstungen gemacht")]
    [InlineData(""" "like": "IronSword", "enchantment": "IronSword" """, "Verzauberung „IronSword“ gibt es")]
    [InlineData(""" "like": "IronSword", "charge": 5 """, "braucht auch eine")]
    [InlineData(""" "like": "IronSword", "recipe": { "at": "oven", "needs": { "IngotIron": 1 } } """, "Werkbank nennen: forge")]
    [InlineData(""" "like": "IronSword", "recipe": { "at": "forge" } """, "fehlt „needs“")]
    [InlineData(""" "like": "IronSword", "recipe": { "at": "forge", "needs": { "IngotIrno": 1 } } """, "Meintest du „IngotIron“?")]
    [InlineData(""" "like": "IronSword", "recipe": { "at": "forge", "needs": { "IngotIron": 0 } } """, "Anzahl zwischen")]
    [InlineData(""" "like": "IronSword", "improve": {} """, "in geschweiften Klammern")]
    public void Unpassende_Angaben_werden_erklaert(string rest, string expected)
    {
        var error = Assert.Throws<InvalidDataException>(() => Build(Game(), $$"""[ { "id": "Mine", "name": "x", {{rest}} } ]"""));
        Assert.StartsWith("items.json, „Mine“: ", error.Message);
        Assert.Contains(expected, error.Message);
    }

    private ModManager Manager(bool withGame)
    {
        var data = Directory.CreateDirectory(Path.Combine(_temp, "game", "Data")).FullName;
        if (withGame)
        {
            File.WriteAllBytes(Path.Combine(data, GameRecords.FileName), FakeGame());
        }

        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(_temp, "ini")).FullName, "Skyrim.ini"), "[General]\r\n");
        File.WriteAllText(Path.Combine(_temp, "ini", "SkyrimPrefs.ini"), "");
        return new ModManager(
            ProfileStore.Open(Path.Combine(_temp, "profiles"), Path.Combine(_temp, "ini"), Path.Combine(_temp, "plugins")),
            new ModLibrary(Path.Combine(_temp, "mods")),
            new ModDeployer(Path.Combine(_temp, "game"), Path.Combine(_temp, "deployed.json"), Path.Combine(_temp, "replaced")));
    }

    [Fact]
    public void Import_baut_das_Plugin_und_beim_Weitergeben_bleibt_es_draussen()
    {
        var manager = Manager(withGame: true);
        using var archive = ModArchive.Open(Zip(_temp, "a.skmod", ("mod.json", Text(Manifest)), ("items.json", Text($"[{Sword}]"))));
        var mod = manager.Import(archive, ModAnalysis.Of(archive));
        manager.SetEnabled(mod, true);
        Assert.Equal("frost.esp", Assert.Single(mod.Plugins).Name);
        Assert.Contains("MySword", ReadBuilt(File.ReadAllBytes(Path.Combine(_temp, "game", "Data", "frost.esp"))).Keys);
        Assert.Contains("*frost.esp", File.ReadAllLines(Path.Combine(_temp, "plugins", "Plugins.txt")));

        var saved = Path.Combine(_temp, "b.skmod");
        manager.CreatePackage(mod, saved);
        using var again = ModArchive.Open(saved);
        Assert.Equal(["items.json", "mod.json"], again.Files.Select(file => file.Path).Order());
        Assert.Null(ModAnalysis.Of(again).Problem);
    }

    [Fact]
    public void Ohne_Skyrim_bleibt_vom_Import_nichts_zurueck()
    {
        var manager = Manager(withGame: false);
        using var archive = ModArchive.Open(Zip(_temp, "a.skmod", ("mod.json", Text(Manifest)), ("items.json", Text($"[{Sword}]"))));
        Assert.Contains("Skyrim.esm fehlt", Assert.Throws<InvalidDataException>(() => manager.Import(archive, ModAnalysis.Of(archive))).Message);
        Assert.Empty(manager.Mods);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_temp, "mods")));
    }

    [Fact]
    public void Eigenes_Plugin_mit_demselben_Namen_wird_abgelehnt()
    {
        using var archive = ModArchive.Open(Zip(_temp, "a.skmod", ("mod.json", Text(Manifest)), ("items.json", Text($"[{Sword}]")), ("data/frost.esp", Plugin(false))));
        Assert.Contains("im Weg", ModAnalysis.Of(archive).Problem);
    }

    /// <summary>Baut das Beispiel mit dem installierten Skyrim, falls NORDCORE_GAME auf seinen Ordner zeigt.</summary>
    [Fact]
    public void Beispiel_passt_zum_installierten_Spiel()
    {
        if (Environment.GetEnvironmentVariable("NORDCORE_GAME") is not { Length: > 0 } folder)
        {
            return;
        }

        var game = new GameRecords(Path.Combine(folder, "Data", GameRecords.FileName));
        var example = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../examples/FrostForge/items.json"));
        var plugin = CustomItems.Build(File.ReadAllBytes(example), game, new ItemLooks("frost-forge", "", game, new GameArchives(Path.Combine(folder, "Data"))));
        var built = ReadBuilt(plugin);
        Assert.Equal(9, built.Count);
        Assert.Contains(built["FrostForgeBlade_Improve"].Fields(), field => field.Type == "CTDA");
        Assert.Contains(built["FrostForgeHelmet_Improve"].Fields(), field => field.Type == "CTDA");
        if (Environment.GetEnvironmentVariable("NORDCORE_OUT") is { Length: > 0 } output)
        {
            File.WriteAllBytes(output, plugin);
        }
    }

    /// <summary>Baut die Kristallwerkstatt über den ganzen Import mit dem installierten Skyrim.</summary>
    [Fact]
    public void Eigenes_Aussehen_passt_zum_installierten_Spiel()
    {
        if (Environment.GetEnvironmentVariable("NORDCORE_GAME") is not { Length: > 0 } folder)
        {
            return;
        }

        using var archive = ModArchive.Open(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../examples/CrystalWorkshop.skmod")));
        var library = new ModLibrary(Path.Combine(_temp, "mods")) { GameData = Path.Combine(folder, "Data") };
        var mod = library.Import(archive, ModAnalysis.Of(archive));
        var built = ReadBuilt(File.ReadAllBytes(library.FileOf(mod, "crystal-workshop.esp")));
        Assert.All(built.Values.SelectMany(record => record.Fields()).Where(field => field.Type.StartsWith("MOD") && field.Data.Length > 5 && field.Data[^1] == 0), field =>
        {
            var model = "meshes/" + Encoding.UTF8.GetString(field.Data).TrimEnd('\0').Replace('\\', '/');
            Assert.True(!ItemLooks.IsBuilt(model) || mod.Files.Contains(model, StringComparer.OrdinalIgnoreCase), model);
        });
        Assert.Equal(built["CrystalBlade_FirstPerson"].Id, BitConverter.ToUInt32(Data(built["CrystalBlade"], "WNAM")));
        Assert.Contains(built["CrystalHelmet"].Fields(), field => field.Type == "MODL" && BitConverter.ToUInt32(field.Data) == built["CrystalHelmet_Worn1"].Id);
        if (Environment.GetEnvironmentVariable("NORDCORE_OUT") is { Length: > 0 } output)
        {
            foreach (var file in mod.Files)
            {
                var target = Path.Combine(output + "-files", file);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(library.FileOf(mod, file), target, true);
            }
        }
    }

    /// <summary>Baut alle Beispiele aus der Anleitung mit dem installierten Skyrim.</summary>
    [Fact]
    public void Beispiele_der_Anleitung_passen_zum_installierten_Spiel()
    {
        if (Environment.GetEnvironmentVariable("NORDCORE_GAME") is not { Length: > 0 } folder)
        {
            return;
        }

        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        var data = Path.Combine(_temp, "data");
        var assets = Directory.CreateDirectory(Path.Combine(data, SkMod.AssetsOf("demo"))).FullName;
        foreach (var file in Directory.GetFiles(Path.Combine(root, "examples/CrystalWorkshop/assets")))
        {
            File.Copy(file, Path.Combine(assets, Path.GetFileName(file)));
        }

        File.Copy(Path.Combine(assets, "crystal.png"), Path.Combine(assets, "klinge.png"));
        var archives = new GameArchives(Path.Combine(folder, "Data"));
        var game = new GameRecords(Path.Combine(folder, "Data", GameRecords.FileName));
        var examples = File.ReadAllText(Path.Combine(root, "docs/skmod.md")).ReplaceLineEndings("\n").Split("```json\n").Skip(1).Select(part => part.Split("```")[0].Trim())
            .Where(part => part.Contains("\"like\"")).Select(part => part.StartsWith('[') ? part : $"[{part}]").ToList();
        // Kurze Beispiele, die in der Anleitung nur im Fließtext stehen.
        examples.Add("""
            [
              { "id": "A1", "name": "A", "like": "SteelSword", "look": "GlassSword" },
              { "id": "A2", "name": "A", "like": "SteelSword", "texture": { "steelsword": "klinge.png" } },
              { "id": "A3", "name": "A", "like": "IngotSteel", "model": "clutter/bucket01.nif" },
              { "id": "A4", "name": "A", "like": "BarrelIngredientUncommon01_NoRespawn", "contents": { "Gold001": 50 } }
            ]
            """);
        Assert.Equal(5, examples.Count);
        foreach (var example in examples)
        {
            if (example.Contains("\"poses\""))
            {
                var built = CustomAnimations.Build(Text(example), "demo", _ => archives.Read("meshes/actors/character/animations/idlewave.hkx"), archives).ToList();
                Assert.All(built, file => Assert.NotEmpty(new HavokImage(file.Content).Objects("hkaAnimationContainer")));
            }
            else
            {
                Assert.NotEmpty(ReadBuilt(CustomItems.Build(Text(example), game, new ItemLooks("demo", data, game, archives))));
            }
        }
    }
}
