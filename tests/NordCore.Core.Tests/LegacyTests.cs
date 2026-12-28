using System.Buffers.Binary;
using System.Text;
using static NordCore.Core.Tests.ModTestFiles;

namespace NordCore.Core.Tests;

public sealed class LegacyTests : IDisposable
{
    private const uint VertexColors = 0x20;
    private const uint ModelSpaceNormals = 0x1000;

    private readonly string _temp = Directory.CreateTempSubdirectory("nordcore-").FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private static byte[] Bytes(Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        write(writer);
        return stream.ToArray();
    }

    private static void Floats(BinaryWriter writer, params float[] values) => Array.ForEach(values, writer.Write);

    private static void Shorts(BinaryWriter writer, params ushort[] values) => Array.ForEach(values, writer.Write);

    /// <summary>Ein Quadrat aus zwei Dreiecken im Format von LE.</summary>
    internal static byte[] Mesh(bool skinned = false, bool strips = false, uint shaderType = 0, uint flags1 = 0, uint flags2 = 0, bool colors = false, params (string, byte[])[] more)
    {
        var blocks = new List<(string Type, byte[] Data)>
        {
            (strips ? "NiTriStrips" : "NiTriShape", Bytes(w =>
            {
                w.Write(0); w.Write(0); w.Write(-1); w.Write(14u);
                Floats(w, 1, 2, 3, 1, 0, 0, 0, 1, 0, 0, 0, 1, 1);
                w.Write(-1); w.Write(1); w.Write(skinned ? 3 : -1);
                w.Write(0); w.Write(-1); w.Write((byte)0);
                w.Write(2); w.Write(-1);
            })),
            (strips ? "NiTriStripsData" : "NiTriShapeData", Bytes(w =>
            {
                w.Write(0); w.Write((ushort)4); w.Write((ushort)0); w.Write((byte)1);
                Floats(w, 0, 0, 0, 10, 0, 0, 0, 10, 0, 10, 10, 0);
                w.Write((ushort)1); w.Write(0u); w.Write((byte)1);
                Floats(w, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1);
                Floats(w, 5, 5, 0, 8);
                w.Write((byte)(colors ? 1 : 0));
                if (colors)
                {
                    Floats(w, [.. Enumerable.Repeat(0.5f, 16)]);
                }

                Floats(w, 0, 0, 1, 0, 0, 1, 1, 1);
                w.Write((ushort)0); w.Write(-1); w.Write((ushort)2);
                if (strips)
                {
                    Shorts(w, 1, 4); w.Write((byte)1); Shorts(w, 0, 1, 2, 3);
                }
                else
                {
                    w.Write(6); w.Write((byte)1); Shorts(w, 0, 1, 2, 2, 1, 3); w.Write((ushort)0);
                }
            })),
            ("BSLightingShaderProperty", Bytes(w => { w.Write(shaderType); w.Write(-1); w.Write(0); w.Write(-1); w.Write(flags1); w.Write(flags2); w.Write(new byte[72]); })),
        };
        if (skinned)
        {
            blocks.Add(("NiSkinInstance", Bytes(w => { w.Write(4); w.Write(5); w.Write(0); w.Write(3); w.Write(0); w.Write(0); w.Write(0); })));
            blocks.Add(("NiSkinData", [1, 2, 3]));
            blocks.Add(("NiSkinPartition", Bytes(w =>
            {
                w.Write(1);
                Shorts(w, 4, 2, 2, 0, 2);
                Shorts(w, 2, 0);
                w.Write((byte)1); Shorts(w, 3, 2, 1, 0);
                w.Write((byte)1); Floats(w, 1, 0, 0.75f, 0.25f, 1, 0, 1, 0);
                w.Write((byte)1); Shorts(w, 3, 2, 1, 1, 2, 0);
                w.Write((byte)1); w.Write(new byte[] { 0, 0, 0, 1, 1, 0, 1, 0 });
                w.Write((byte)0); w.Write((byte)1);
            })));
        }

        blocks.AddRange(more);
        return Bytes(w =>
        {
            w.Write(Encoding.ASCII.GetBytes("Gamebryo File Format, Version 20.2.0.7\n"));
            w.Write(0x14020007u); w.Write((byte)1); w.Write(12u); w.Write(blocks.Count); w.Write(83u);
            w.Write(new byte[] { 1, 0, 1, 0, 1, 0 });
            w.Write((ushort)blocks.Count);
            blocks.ForEach(block => { w.Write(block.Type.Length); w.Write(Encoding.ASCII.GetBytes(block.Type)); });
            blocks.ForEach(block => w.Write((ushort)blocks.IndexOf(block)));
            blocks.ForEach(block => w.Write(block.Data.Length));
            w.Write(1); w.Write(4); w.Write(4); w.Write("Form"u8);
            w.Write(0);
            blocks.ForEach(block => w.Write(block.Data));
            w.Write(1); w.Write(0);
        });
    }

    private static List<(string Type, byte[] Data)> Parse(byte[] file)
    {
        using var reader = new BinaryReader(new MemoryStream(file));
        reader.ReadBytes(39 + 9);
        var count = reader.ReadInt32();
        Assert.Equal(100u, reader.ReadUInt32());
        reader.ReadBytes(6);
        string Text() => Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadInt32()));
        var types = Enumerable.Range(0, reader.ReadUInt16()).Select(_ => Text()).ToList();
        var indices = Enumerable.Range(0, count).Select(_ => reader.ReadUInt16()).ToList();
        var sizes = Enumerable.Range(0, count).Select(_ => reader.ReadInt32()).ToList();
        var strings = reader.ReadInt32();
        reader.ReadInt32();
        Assert.Equal(["Form", "NordCore"], Enumerable.Range(0, strings).Select(_ => Text()));
        reader.ReadInt32();
        var blocks = sizes.Select((size, i) => (types[indices[i]], reader.ReadBytes(size))).ToList();
        Assert.Equal([1, 0], new[] { reader.ReadInt32(), reader.ReadInt32() });
        Assert.Equal(file.Length, reader.BaseStream.Position);
        return blocks;
    }

    // Eine Zusatzangabe ist dazugekommen, deshalb beginnt der neue Teil vier Byte später als in LE.
    private const int ShapeEnd = 76;

    private static ulong Layout(byte[] shape) => BinaryPrimitives.ReadUInt64LittleEndian(shape.AsSpan(ShapeEnd + 28));

    private static ushort[] ShortsAt(byte[] data, int offset, int count) =>
        Enumerable.Range(0, count).Select(i => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + i * 2))).ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Einfaches_Modell_buendelt_die_Angaben_je_Punkt(bool strips)
    {
        var file = Mesh(strips: strips, more: ("UnbekannterBlock", [9, 8, 7]));
        Assert.True(LegacyMesh.IsLegacy(file));
        var blocks = Parse(LegacyMesh.Convert(file));
        Assert.Equal(["BSTriShape", "NiIntegerExtraData", "BSLightingShaderProperty", "UnbekannterBlock"], blocks.Select(block => block.Type));
        Assert.Equal([9, 8, 7], blocks[3].Data);

        var shape = blocks[0].Data;
        // Derselbe Aufbau wie bei Skyrims eigenen Waffen.
        Assert.Equal(0x1B00000650407u, Layout(shape));
        Assert.Equal([2, 4], ShortsAt(shape, ShapeEnd + 36, 2));
        Assert.Equal(4 * 28 + 12, BitConverter.ToInt32(shape, ShapeEnd + 40));
        var vertices = ShapeEnd + 44;
        Assert.Equal(10f, BitConverter.ToSingle(shape, vertices + 28));
        Assert.Equal((Half)1, BitConverter.ToHalf(shape, vertices + 28 + 16));
        Assert.Equal([128, 128, 255], shape[(vertices + 20)..(vertices + 23)]);
        // Tangente nach V, also Y. Bitangente nach U, also X.
        Assert.Equal([128, 255, 128], shape[(vertices + 24)..(vertices + 27)]);
        Assert.Equal(1f, BitConverter.ToSingle(shape, vertices + 12), 3);
        Assert.Equal([0, 1, 2, 2, 1, 3], ShortsAt(shape, vertices + 4 * 28, 6));
        Assert.Equal(shape.Length, vertices + 4 * 28 + 12 + 4);
    }

    [Fact]
    public void Modell_mit_Knochen_legt_alles_in_die_NiSkinPartition()
    {
        var blocks = Parse(LegacyMesh.Convert(Mesh(skinned: true)));
        var shape = blocks[0].Data;
        Assert.Equal(0x5B0007065040Au, Layout(shape));
        Assert.Equal(new byte[12], shape[(ShapeEnd + 36)..]);
        Assert.Equal([1, 2, 3], blocks[4].Data);
        Assert.Equal(2u, BitConverter.ToUInt32(blocks[2].Data, 16) & 2);

        var skin = blocks[5].Data;
        Assert.Equal([1, 160, 40], Enumerable.Range(0, 3).Select(i => BitConverter.ToInt32(skin, i * 4)));
        // Punkt 2 steht im Abschnitt an zweiter Stelle und hängt an Knochen 2 und 0.
        var vertex = 20 + 2 * 40 + 28;
        Assert.Equal([(Half)0.75, (Half)0.25], new[] { BitConverter.ToHalf(skin, vertex), BitConverter.ToHalf(skin, vertex + 2) });
        Assert.Equal([2, 0, 0, 0], skin[(vertex + 8)..(vertex + 12)]);
        // Dreiecke zählen jetzt über das ganze Modell und stehen zweimal da.
        Assert.Equal([0, 1, 2, 2, 1, 3], ShortsAt(skin, skin.Length - 12, 6));
        var part = 20 + 160;
        Assert.Equal([4, 2, 2, 0, 4], ShortsAt(skin, part, 5));
        Assert.Equal([0, 1, 2, 2, 1, 3], ShortsAt(skin, part + 10 + 4 + 1 + 8 + 1 + 64 + 1, 6));
    }

    [Theory]
    [InlineData(true, VertexColors, 0x3B00007650408u, VertexColors)]
    [InlineData(true, 0u, 0x1B00000650407u, 0u)]
    [InlineData(false, VertexColors, 0x1B00000650407u, 0u)]
    public void Farben_und_Angaben_im_Shader_passen_zusammen(bool colors, uint flags, ulong layout, uint expected)
    {
        var blocks = Parse(LegacyMesh.Convert(Mesh(colors: colors, flags2: flags)));
        Assert.Equal(layout, Layout(blocks[0].Data));
        Assert.Equal(expected, BitConverter.ToUInt32(blocks[2].Data, 20));
    }

    [Fact]
    public void Haut_mit_eigenen_Normalen_in_der_Textur_bekommt_keine_im_Modell() =>
        Assert.Equal(0x300000000405u, Layout(Parse(LegacyMesh.Convert(Mesh(flags1: ModelSpaceNormals)))[0].Data));

    [Fact]
    public void Nicht_umwandelbares_wird_abgelehnt()
    {
        void Refused(byte[] file, string reason) => Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => LegacyMesh.Convert(file)).Message);
        Refused(Mesh(shaderType: 4), "Gesicht");
        Refused(Mesh(more: ("NiParticleSystem", [])), "Partikel");
        var mesh = Mesh(skinned: true);
        for (var length = 60; length < mesh.Length; length += 7)
        {
            Assert.Throws<InvalidDataException>(() => LegacyMesh.Convert(mesh[..length]));
        }
    }

    private static byte[] Texture(uint kind, uint bits, uint[] masks, params byte[] pixels) => Bytes(w =>
    {
        w.Write("DDS "u8); w.Write(124u); w.Write(0x8100Fu); w.Write(1u); w.Write(2u); w.Write(6u); w.Write(new byte[52]);
        w.Write(32u); w.Write(kind); w.Write(0u); w.Write(bits); Array.ForEach(masks, w.Write); w.Write(new byte[20]);
        w.Write(pixels);
    });

    [Fact]
    public void Alte_Texturen_bekommen_32_Bit_mit_Alpha()
    {
        var bgr = LegacyTexture.Convert(Texture(0x40, 24, [0xFF0000, 0xFF00, 0xFF, 0], 1, 2, 3, 4, 5, 6));
        Assert.Equal([1, 2, 3, 255, 4, 5, 6, 255], bgr[128..]);
        Assert.False(LegacyTexture.IsLegacy(bgr));
        var small = LegacyTexture.Convert(Texture(0x41, 16, [0x7C00, 0x3E0, 0x1F, 0x8000], 0x1F, 0x80, 0x00, 0x7C));
        Assert.Equal([255, 0, 0, 255, 0, 0, 255, 0], small[128..]);
        Assert.False(LegacyTexture.IsLegacy(Texture(0x41, 32, [0xFF0000, 0xFF00, 0xFF, 0xFF000000], new byte[8])));
        Assert.False(LegacyTexture.IsLegacy(Texture(0x4, 0, [0, 0, 0, 0], new byte[8])));
    }

    [Fact]
    public void Import_wandelt_um_und_nennt_den_Rest()
    {
        var bad = Mesh(shaderType: 4);
        var file = Zip(_temp, "alt.zip", ("meshes/gut.nif", Mesh()), ("meshes/kopf.nif", bad), ("textures/a.dds", Text("neu")),
            ("meshes/lauf.hkx", [0x57, 0xE0, 0xE0, 0x57, 0x10, 0xC0, 0xC0, 0x10, .. new byte[8], 4, 1, 0, 1]), ("Alt.bsa", [.. "BSA\0"u8, 104, 0, 0, 0, 0]));
        var library = new ModLibrary(Path.Combine(_temp, "mods"));
        using var archive = ModArchive.Open(file);
        var mod = library.Import(archive, ModAnalysis.Of(archive));

        Assert.Equal("1 Modell", mod.Legacy!.Summary);
        Assert.Equal(3, mod.Legacy.Open.Count);
        Assert.Contains("kopf.nif", mod.Legacy.Open[0]);
        Assert.Contains("lauf.hkx", mod.Legacy.Open[1]);
        Assert.False(LegacyMesh.IsLegacy(File.ReadAllBytes(library.FileOf(mod, "meshes/gut.nif"))));
        Assert.Equal(bad, File.ReadAllBytes(library.FileOf(mod, "meshes/kopf.nif")));
        Assert.Equal(mod.Legacy.Open, Assert.Single(new ModLibrary(Path.Combine(_temp, "mods")).Mods).Legacy!.Open);
    }
}
