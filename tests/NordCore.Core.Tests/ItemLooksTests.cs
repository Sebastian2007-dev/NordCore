using System.Numerics;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class ItemLooksTests : IDisposable
{
    private const string Cube = """
        o Eins
        v 0 0 0
        v 2 0 0
        v 2 4 0
        v 0 4 0
        vt 0 0
        vt 1 0.25
        vn 0 0 1
        f 1/1/1 2/2/1 3/1/1 4/1/1
        o Zwei
        v 0 0 6
        v 1 0 6
        v 0 1 6
        f -3/1/1 -2/1/1 -1/1/1
        """;

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;

    public ItemLooksTests()
    {
        Directory.CreateDirectory(Path.Combine(_temp, "NordCore/Mods/frost/assets"));
        File.WriteAllBytes(Asset("rot.png"), Png(4, 4, 0xFF, 0x20, 0x10));
        File.WriteAllText(Asset("form.obj"), Cube);
        File.WriteAllBytes(Path.Combine(_temp, "Skyrim - Meshes0.bsa"), FakeGame.Archive(
            ("meshes\\truhe.nif", Encoding.ASCII.GetBytes("nur zum Zählen")), ("meshes\\ding.nif", Mesh())));
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private string Asset(string name) => Path.Combine(_temp, "NordCore/Mods/frost/assets", name);

    private static byte[] Png(int width, int height, byte red, byte green, byte blue)
    {
        var pixels = Enumerable.Range(0, width * height).SelectMany(_ => new[] { blue, green, red, (byte)200 }).ToArray();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
        using var file = new MemoryStream();
        encoder.Save(file);
        return file.ToArray();
    }

    // Wie jedes Modell in Skyrim: ein Knoten mit der Form darunter.
    private static byte[] Mesh()
    {
        var nif = NifFile.Read(LegacyMesh.Convert(LegacyTests.Mesh()));
        var shape = nif.Add(nif.Blocks[0].Type, nif.Blocks[0].Data);
        nif.Blocks[0] = new NifBlock("BSFadeNode",
        [
            .. BitConverter.GetBytes(-1), .. new byte[4], .. BitConverter.GetBytes(-1), .. BitConverter.GetBytes(14), .. new byte[12],
            .. new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 1 }.SelectMany(BitConverter.GetBytes), .. BitConverter.GetBytes(-1), .. BitConverter.GetBytes(1), .. BitConverter.GetBytes(shape),
        ]);
        var set = nif.Add("BSShaderTextureSet", [.. BitConverter.GetBytes(2), .. new[] { "textures\\stein.dds", "textures\\stein_n.dds" }.SelectMany(text => (byte[])[.. BitConverter.GetBytes(text.Length), .. Encoding.ASCII.GetBytes(text)])]);
        BitConverter.GetBytes(set).CopyTo(nif.Blocks.Single(block => block.Type == "BSLightingShaderProperty").Data, 40);
        return nif.Write();
    }

    private GameRecords Game()
    {
        static byte[] Name(string text) => [.. Encoding.ASCII.GetBytes(text), 0];
        static byte[] Field(string type, byte[] data) => [.. Encoding.ASCII.GetBytes(type), .. BitConverter.GetBytes((ushort)data.Length), .. data];
        static byte[] Group(string kind, uint id, string name, params byte[][] fields)
        {
            byte[] content = [.. Field("EDID", Name(name)), .. fields.SelectMany(field => field)];
            byte[] record = [.. Encoding.ASCII.GetBytes(kind), .. BitConverter.GetBytes(content.Length), .. new byte[4], .. BitConverter.GetBytes(id), .. new byte[4], 44, 0, 0, 0, .. content];
            return [.. "GRUP"u8, .. BitConverter.GetBytes(24 + record.Length), .. Encoding.ASCII.GetBytes(kind), .. new byte[12], .. record];
        }

        byte[] text = [1, 2, 3, 4];
        File.WriteAllBytes(Path.Combine(_temp, GameRecords.FileName),
        [
            .. Plugin(true),
            .. Group("ACTI", 0x100, "Stein", Field("VMAD", [9]), Field("FULL", text), Field("MODL", Name("ding.nif")), Field("RNAM", text)),
            .. Group("MISC", 0x101, "Gold", Field("FULL", text), Field("DATA", new byte[8])),
            .. Group("CONT", 0x102, "Fass", Field("FULL", text), Field("MODL", Name("ding.nif")), Field("COCT", [1, 0, 0, 0]), Field("CNTO", new byte[8]), Field("DATA", [3, 0, 0, 0, 0])),
            .. Group("LIGH", 0x103, "Fackel", Field("DATA", new byte[48])),
            .. Group("STAT", 0x104, "Fels", Field("MODL", Name("ding.nif")), Field("MODT", text)),
            .. Group("ENCH", 0x105, "Zauber"),
        ]);
        return new GameRecords(Path.Combine(_temp, GameRecords.FileName));
    }

    private (Dictionary<string, GameRecord> Records, Dictionary<string, byte[]> Files) Build(string json)
    {
        var game = Game();
        var looks = new ItemLooks("frost", _temp, game, new GameArchives(_temp));
        return (CustomItemsTests.ReadBuilt(CustomItems.Build(Text(json), game, looks)), looks.Files);
    }

    private static byte[] Data(GameRecord record, string type) => Assert.Single(record.Fields(), field => field.Type == type).Data;

    [Fact]
    public void Weltobjekte_uebernehmen_Handlung_Inhalt_und_Licht()
    {
        var (built, _) = Build("""
            [ { "id": "MyStone", "name": "Stein", "like": "Stein", "action": "Berühren" }, { "id": "MyRock", "like": "Fels" },
              { "id": "MyBarrel", "name": "Fass", "like": "Fass", "contents": { "Gold": 5 } }, { "id": "MyLight", "like": "Fackel", "color": "#FF8001", "radius": 300 } ]
            """);
        Assert.Equal("Berühren\0", Encoding.UTF8.GetString(Data(built["MyStone"], "RNAM")));
        // Skripte der Vorlage gehören oft zu einer Quest.
        Assert.DoesNotContain(built["MyStone"].Fields(), field => field.Type == "VMAD");
        Assert.Equal(["EDID", "MODL", "MODT"], built["MyRock"].Fields().Select(field => field.Type));
        Assert.Equal(["EDID", "FULL", "MODL", "COCT", "CNTO", "DATA"], built["MyBarrel"].Fields().Select(field => field.Type));
        Assert.Equal([1, 1, 0, 0, 5, 0, 0, 0], Data(built["MyBarrel"], "CNTO"));
        // Ohne diese Angabe würde Skyrim die Truhe immer wieder leeren.
        Assert.Equal(1, Data(built["MyBarrel"], "DATA")[0]);
        var light = Data(built["MyLight"], "DATA");
        Assert.Equal((300, 0xFF, 0x80, 0x01), (BitConverter.ToInt32(light, 4), light[8], light[9], light[10]));
    }

    [Fact]
    public void Neue_Textur_aendert_nur_die_Kopie_des_Modells()
    {
        var (built, files) = Build("""[ { "id": "MyRock", "like": "Fels", "texture": "rot.png" } ]""");
        Assert.Equal("nordcore\\frost\\MyRock.nif\0", Encoding.UTF8.GetString(Data(built["MyRock"], "MODL")));
        Assert.DoesNotContain(built["MyRock"].Fields(), field => field.Type == "MODT");
        Assert.Equal("rot", ModelBuilder.MainTexture(files["meshes/nordcore/frost/MyRock.nif"]));
        var original = new GameArchives(_temp).Read("meshes/ding.nif")!;
        Assert.Equal("stein", ModelBuilder.MainTexture(original));
        Assert.Equal(ModelBuilder.BoundsOf(original), ModelBuilder.BoundsOf(files["meshes/nordcore/frost/MyRock.nif"]));
        var texture = files["textures/nordcore/frost/rot.dds"];
        Assert.Equal([0x10, 0x20, 0xFF, 200], texture[128..132]);
    }

    [Fact]
    public void Eigenes_Modell_passt_sich_der_Groesse_der_Vorlage_an()
    {
        var (_, files) = Build("""[ { "id": "MyRock", "like": "Fels", "model": "form.obj", "texture": "rot.png", "scale": 2 } ]""");
        var model = files["meshes/nordcore/frost/MyRock.nif"];
        Assert.Equal("rot", ModelBuilder.MainTexture(model));
        static float Longest(byte[] file) => ModelBuilder.BoundsOf(file) is var (low, high) ? Math.Max(high.X - low.X, Math.Max(high.Y - low.Y, high.Z - low.Z)) : 0;
        Assert.InRange(Longest(model) / Longest(Mesh()), 1f, 4f);
    }

    [Theory]
    [InlineData(""" "texture": "fehlt.png" """, "assets/fehlt.png fehlt")]
    [InlineData(""" "texture": "../../../ding.png" """, "fehlt")]
    [InlineData(""" "texture": "form.obj" """, ".png oder .jpg")]
    [InlineData(""" "texture": { "andere.dds": "rot.png" } """, "hat dieses Modell nicht. Möglich sind")]
    [InlineData(""" "normal": "rot.png" """, "braucht auch eine")]
    [InlineData(""" "scale": 2 """, "nur zusammen mit einem Modell")]
    [InlineData(""" "look": "Fels", "model": "form.obj" """, "nicht beides")]
    [InlineData(""" "look": "Fass" """, "etwas anderes als die Vorlage")]
    [InlineData(""" "model": "form.obj" """, "gehört auch eine „texture“")]
    [InlineData(""" "model": "form.fbx" """, ".obj oder .nif")]
    [InlineData(""" "model": "gibtesnicht.nif" """, "weder in Skyrim")]
    public void Unpassendes_Aussehen_wird_erklaert(string rest, string expected)
    {
        var error = Assert.Throws<InvalidDataException>(() => Build($$"""[ { "id": "Mine", "like": "Fels", {{rest}} } ]"""));
        Assert.StartsWith("items.json, „Mine“: ", error.Message);
        Assert.Contains(expected, error.Message);
    }

    [Theory]
    [InlineData(""" "like": "Fackel", "color": "rot" """, "Farbe wie")]
    [InlineData(""" "like": "Fass", "name": "x", "contents": { "Zauber": 1 } """, "Zauber")]
    [InlineData(""" "like": "Stein" """, "„name“ fehlt")]
    public void Unpassende_Weltobjekte_werden_erklaert(string rest, string expected) =>
        Assert.Contains(expected, Assert.Throws<InvalidDataException>(() => Build($$"""[ { "id": "Mine", {{rest}} } ]""")).Message);

    [Theory]
    [InlineData(4, 4, 4, 4)]
    [InlineData(100, 30, 128, 32)]
    [InlineData(1, 1, 4, 4)]
    public void Bilder_bekommen_passende_Seiten_und_alle_Stufen(int width, int height, int expectedWidth, int expectedHeight)
    {
        var texture = ImageTexture.ToDds(Png(width, height, 10, 20, 30));
        Assert.Equal((expectedHeight, expectedWidth), (BitConverter.ToInt32(texture, 12), BitConverter.ToInt32(texture, 16)));
        var (size, levels) = (0, 1);
        for (var (w, h) = (expectedWidth, expectedHeight); ; (w, h) = (Math.Max(1, w / 2), Math.Max(1, h / 2)), levels++)
        {
            size += w * h * 4;
            if (w == 1 && h == 1)
            {
                break;
            }
        }

        Assert.Equal((128 + size, levels), (texture.Length, BitConverter.ToInt32(texture, 28)));
        Assert.Equal([30, 20, 10], texture[^4..^1]);
    }

    [Fact]
    public void Kaputte_und_zu_grosse_Bilder_werden_abgelehnt()
    {
        Assert.Contains("nicht lesbar", Assert.Throws<InvalidDataException>(() => ImageTexture.ToDds([1, 2, 3])).Message);
        Assert.Contains("zu groß", Assert.Throws<InvalidDataException>(() => ImageTexture.ToDds(Png(4097, 1, 0, 0, 0))).Message);
    }

    [Fact]
    public void Modelle_als_Text_liefern_Dreiecke_und_Teile()
    {
        var model = ObjModel.Read(Text(Cube));
        Assert.Equal(9, model.Triangles.Length);
        Assert.Equal(7, model.Points.Length);
        Assert.Equal(2, model.Parts.Count);
        Assert.Contains(new Vector2(1, 0.75f), model.Uvs);
        void Refused(string text, string expected) => Assert.Contains(expected, Assert.Throws<InvalidDataException>(() => ObjModel.Read(Text(text))).Message);
        Refused("v 0 0 0", "keine Flächen");
        Refused("v 0 0 0\nf 1 2 3", "Zeile 2");
        Refused("v 0 x 0", "Zeile 1");
    }

    [Fact]
    public void Gepackte_Daten_wiederholen_auch_was_sich_ueberlappt()
    {
        // Drei Zeichen am Stück, dann zehn Zeichen von drei Stellen davor, am Ende ein einzelnes.
        byte[] block = [0x36, .. "abc"u8, 3, 0, 0x10, .. "!"u8];
        byte[] packed = [0x04, 0x22, 0x4D, 0x18, 0x40, 0x70, 0, .. BitConverter.GetBytes(block.Length), .. block, 0, 0, 0, 0];
        Assert.Equal("abcabcabcabca!", Encoding.ASCII.GetString(Lz4.Decode(packed, 14)));
        Assert.Throws<InvalidDataException>(() => Lz4.Decode(packed, 13));
        Assert.Throws<InvalidDataException>(() => Lz4.Decode(packed[..12], 14));
    }

    [Fact]
    public void Bilder_im_Ordner_data_werden_beim_Import_zu_Texturen()
    {
        using var archive = ModArchive.Open(Zip(_temp, "a.skmod", ("mod.json", Text("""{ "skmod": 1, "id": "frost", "name": "Frost" }""")),
            ("data/textures/a.png", Png(4, 4, 1, 2, 3)), ("data/textures/b.png", Png(4, 4, 1, 2, 3)), ("data/textures/b.dds", Text("eigene"))));
        var library = new ModLibrary(Path.Combine(_temp, "mods"));
        var mod = library.Import(archive, ModAnalysis.Of(archive));
        Assert.Contains("textures/a.dds", mod.Files);
        Assert.DoesNotContain("textures/a.png", mod.Files);
        Assert.Equal("DDS "u8.ToArray(), File.ReadAllBytes(library.FileOf(mod, "textures/a.dds"))[..4]);
        Assert.Equal("eigene", File.ReadAllText(library.FileOf(mod, "textures/b.dds")));
    }
}
