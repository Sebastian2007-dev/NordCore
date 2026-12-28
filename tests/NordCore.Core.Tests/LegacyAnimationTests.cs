using System.Text;
using NordCore.Core;

namespace NordCore.Core.Tests;

public sealed class LegacyAnimationTests
{
    // Eine kleine Animation im Austauschformat: alle Arten von Feldern kommen vor.
    private const string Xml = """
        <?xml version="1.0" encoding="utf-8"?>
        <hktagfile version="1">
          <object id="#0001" type="hkRootLevelContainer">
            <array name="namedVariants" size="1">
              <struct><string name="name">Bewegung</string><string name="className">hkaAnimationContainer</string><ref name="variant">#0002</ref></struct>
            </array>
          </object>
          <object id="#0002" type="hkaAnimationContainer">
            <array name="animations" size="1"><ref>#0003</ref></array>
            <array name="bindings" size="1"><ref>#0005</ref></array>
          </object>
          <object id="#0003" type="hkaSplineCompressedAnimation">
            <int name="type">5</int>
            <real name="duration">x40000000 <!-- 2.0 --></real>
            <int name="numberOfTransformTracks">2</int>
            <ref name="extractedMotion">#0004</ref>
            <array name="annotationTracks" size="2"><ref>#0006</ref><ref>#0007</ref></array>
            <array name="blockOffsets" size="1">0</array>
            <array name="data" size="5">1 2 3 254 255</array>
          </object>
          <object id="#0004" type="hkaDefaultAnimatedReferenceFrame">
            <vec4 name="up">x00000000 x00000000 x3f800000 x00000000</vec4>
            <array name="referenceFrameSamples" size="2"><vec4>x3f800000 x0 x0 x0</vec4><vec4>x40000000 x0 x0 x0</vec4></array>
          </object>
          <object id="#0005" type="hkaAnimationBinding">
            <string name="originalSkeletonName">NPC Root [Root]</string>
            <ref name="animation">#0003</ref>
            <array name="transformTrackToBoneIndices" size="2">0 -1</array>
          </object>
          <object id="#0006" type="hkaAnnotationTrack"><string name="trackName">Erster</string></object>
          <object id="#0007" type="hkaAnnotationTrack">
            <array name="annotations" size="1"><struct><real name="time">x3f000000</real><string name="text">SoundPlay</string></struct></array>
          </object>
        </hktagfile>
        """;

    private static byte[] Old() => HavokPackfile.Write(HavokTagfile.ReadXml(Encoding.UTF8.GetBytes(Xml)), 4);

    [Fact]
    public void Alte_Animationen_behalten_alle_Werte()
    {
        var old = Old();
        Assert.True(LegacyAnimation.IsLegacy(old));
        var converted = LegacyAnimation.Convert(old);
        Assert.False(LegacyAnimation.IsLegacy(converted));
        Assert.Equal(8, converted[16]);

        // Beide Wege führen zur selben Datei, und der Rückweg ergibt wieder dieselbe alte.
        Assert.Equal(LegacyAnimation.Convert(Encoding.UTF8.GetBytes(Xml)), converted);
        Assert.Equal(old, HavokPackfile.Write(HavokPackfile.Read(old), 4));

        var variants = Assert.IsType<object?[]>(HavokPackfile.Read(old).Values[0]);
        var container = Assert.IsType<HavokObject>(Assert.IsType<HavokObject>(variants[0]).Values[2]);
        var animation = Assert.IsType<HavokObject>(Assert.IsType<object?[]>(container.Values[2])[0]);
        Assert.Equal("hkaSplineCompressedAnimation", animation.Type.Name);
        Assert.Equal(BitConverter.GetBytes(2f), animation.Values[2]);
        var tracks = Assert.IsType<object?[]>(animation.Values[6]);
        Assert.Equal("Erster"u8.ToArray(), Assert.IsType<HavokObject>(tracks[0]).Values[0]);
        Assert.Contains(animation.Values, value => value is byte[] { Length: 5 } data && data.SequenceEqual((byte[])[1, 2, 3, 254, 255]));
        var binding = Assert.IsType<HavokObject>(Assert.IsType<object?[]>(container.Values[3])[0]);
        Assert.Same(animation, binding.Values[2]);
        Assert.Equal([0, 0, 255, 255], Assert.IsType<byte[]>(binding.Values[3]));
    }

    [Fact]
    public void Unbekannte_Inhalte_gehen_nicht_still_verloren()
    {
        var file = Xml.Replace("hkaDefaultAnimatedReferenceFrame", "hkbBehaviorGraph");
        Assert.Contains("hkbBehaviorGraph", Assert.Throws<InvalidDataException>(() => LegacyAnimation.Convert(Encoding.UTF8.GetBytes(file))).Message);
        file = Xml.Replace("\"blockOffsets\"", "\"unbekannt\"");
        Assert.Contains("unbekannt", Assert.Throws<InvalidDataException>(() => LegacyAnimation.Convert(Encoding.UTF8.GetBytes(file))).Message);
    }

    [Fact]
    public void Beschaedigte_Dateien_werden_abgelehnt_statt_abzustuerzen()
    {
        var old = Old();
        var random = new Random(7);
        for (var round = 0; round < 3000; round++)
        {
            var broken = old[..(round % 3 == 0 ? random.Next(24, old.Length) : old.Length)];
            for (var change = 0; change < 3; change++)
            {
                broken[random.Next(20, broken.Length)] = (byte)random.Next(256);
            }

            TryConvert(broken);
        }

        // Dasselbe für das binäre Austauschformat, hier mit reinem Zufall hinter dem Kopf.
        for (var round = 0; round < 3000; round++)
        {
            var broken = new byte[200];
            random.NextBytes(broken);
            byte[] start = [0x1E, 0x0D, 0xB0, 0xCA, 0xCE, 0xFA, 0x11, 0xD0, 2, 6, 4];
            start.CopyTo(broken, 0);
            TryConvert(broken);
        }
    }

    private static void TryConvert(byte[] file)
    {
        try
        {
            LegacyAnimation.Convert(file);
        }
        catch (InvalidDataException)
        {
            // So soll es sein. Jede andere Ausnahme lässt den Test scheitern.
        }
    }
}
