using System.Numerics;
using System.Runtime.InteropServices;

namespace NordCore.Core;

/// <summary>Lage eines Knochens zu seinem übergeordneten Knochen.</summary>
internal record struct BoneTransform(Vector3 Position, Quaternion Rotation, Vector3 Scale);

/// <summary>
/// Liest und schreibt hkaSplineCompressedAnimation, das Format aller Bewegungen in Skyrim: je Knochen eine Kurve für Lage, Drehung und Größe,
/// mit 16 Bit je Zahl und 40 Bit je Drehung.
/// </summary>
internal static class SplineAnimation
{
    public const int MostFrames = 256;

    private const byte Quantization = 0x45;
    private const float QuaternionRange = 0.70710678f;
    private const int QuaternionSteps = 2047;

    /// <summary>Die Haltung im ersten Bild.</summary>
    /// <exception cref="InvalidDataException">Die Animation ist anders gepackt als die von Skyrim.</exception>
    public static BoneTransform[] FirstFrame(HavokObject animation)
    {
        if (animation.Type.Name != "hkaSplineCompressedAnimation" || Get(animation, "data") is not { } data)
        {
            throw Unknown();
        }

        try
        {
            var reader = new Reader(data, BitConverter.ToInt32(Get(animation, "maskAndQuantizationSize")));
            var result = new BoneTransform[BitConverter.ToInt32(Get(animation, "numberOfTransformTracks"))];
            for (var track = 0; track < result.Length; track++)
            {
                var mask = data.AsSpan(track * 4, 4);
                if (mask[0] != Quantization)
                {
                    throw Unknown();
                }

                result[track] = new BoneTransform(reader.Vector(mask[1], 0), reader.Rotation(mask[2]), reader.Vector(mask[3], 1));
            }

            return result;
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException)
        {
            throw Unknown();
        }
    }

    /// <summary>Ersetzt den Inhalt der Animation. Was sich nie bewegt, kostet nur einen einzigen Wert.</summary>
    /// <param name="frames">Je Bild alle Knochen, höchstens <see cref="MostFrames"/> Bilder in gleichem Abstand.</param>
    public static void Fill(HavokObject animation, IReadOnlyList<BoneTransform[]> frames, float duration)
    {
        var tracks = frames[0].Length;
        var data = new MemoryStream();
        data.SetLength(tracks * 4);
        data.Position = data.Length;
        var masks = new byte[tracks * 4];
        for (var track = 0; track < tracks; track++)
        {
            var bone = frames.Select(frame => frame[track]).ToArray();
            masks[track * 4] = Quantization;
            masks[(track * 4) + 1] = Vectors(data, bone.Select(item => item.Position).ToArray(), 0);
            masks[(track * 4) + 2] = Rotations(data, bone.Select(item => item.Rotation).ToArray());
            masks[(track * 4) + 3] = Vectors(data, bone.Select(item => item.Scale).ToArray(), 1);
        }

        var end = (int)data.Position;
        Align(data, 16);
        data.Position = 0;
        data.Write(masks);
        var step = duration / (frames.Count - 1);
        void Set(string name, object? value) => animation.Values[Index(animation, name)] = value;
        Set("duration", BitConverter.GetBytes(duration));
        Set("numberOfTransformTracks", BitConverter.GetBytes(tracks));
        Set("numberOfFloatTracks", BitConverter.GetBytes(0));
        Set("extractedMotion", null);
        Set("numFrames", BitConverter.GetBytes(frames.Count));
        Set("numBlocks", BitConverter.GetBytes(1));
        Set("maxFramesPerBlock", BitConverter.GetBytes(MostFrames));
        Set("maskAndQuantizationSize", BitConverter.GetBytes(tracks * 4));
        Set("blockDuration", BitConverter.GetBytes((MostFrames - 1) * step));
        Set("blockInverseDuration", BitConverter.GetBytes(1 / ((MostFrames - 1) * step)));
        Set("frameDuration", BitConverter.GetBytes(step));
        Set("blockOffsets", BitConverter.GetBytes(0));
        Set("floatBlockOffsets", BitConverter.GetBytes(end));
        Set("transformOffsets", null);
        Set("floatOffsets", null);
        Set("data", data.ToArray());
    }

    internal static byte[]? Get(HavokObject target, string name) => target.Values[Index(target, name)] as byte[];

    internal static int Index(HavokObject target, string name) => Array.FindIndex(target.Type.Members, member => member.Name == name);

    private static InvalidDataException Unknown() => new("Die Bewegung ist anders gepackt als die von Skyrim.");

    private static void Align(Stream data, int size)
    {
        while (data.Position % size != 0)
        {
            data.WriteByte(0);
        }
    }

    // Eine Kurve aus geraden Stücken mit einem Punkt je Bild.
    private static void Knots(Stream data, int frames)
    {
        data.Write(BitConverter.GetBytes((ushort)(frames - 1)));
        data.WriteByte(1);
        data.WriteByte(0);
        for (var frame = 0; frame < frames; frame++)
        {
            data.WriteByte((byte)frame);
        }

        data.WriteByte((byte)(frames - 1));
    }

    private static byte Vectors(MemoryStream data, Vector3[] values, float normal)
    {
        var moves = Enumerable.Range(0, 3).Select(axis => values.Any(value => value[axis] != values[0][axis])).ToArray();
        var mask = 0;
        if (moves.Contains(true))
        {
            Knots(data, values.Length);
            Align(data, 4);
        }

        var ranges = new (float Low, float Size)[3];
        for (var axis = 0; axis < 3; axis++)
        {
            if (moves[axis])
            {
                var (low, high) = (values.Min(value => value[axis]), values.Max(value => value[axis]));
                ranges[axis] = (low, high - low);
                data.Write(BitConverter.GetBytes(low));
                data.Write(BitConverter.GetBytes(high));
                mask |= 0x10 << axis;
            }
            else if (values[0][axis] != normal)
            {
                data.Write(BitConverter.GetBytes(values[0][axis]));
                mask |= 1 << axis;
            }
        }

        foreach (var value in moves.Contains(true) ? values : [])
        {
            for (var axis = 0; axis < 3; axis++)
            {
                if (moves[axis])
                {
                    data.Write(BitConverter.GetBytes((ushort)Math.Round((value[axis] - ranges[axis].Low) / ranges[axis].Size * ushort.MaxValue)));
                }
            }
        }

        Align(data, 4);
        return (byte)mask;
    }

    private static byte Rotations(MemoryStream data, Quaternion[] values)
    {
        var moves = values.Any(value => value != values[0]);
        if (moves)
        {
            Knots(data, values.Length);
        }

        foreach (var value in moves ? values : [values[0]])
        {
            data.Write(Pack(value));
        }

        Align(data, 4);
        return moves ? (byte)0xF0 : (byte)0x0F;
    }

    // Die größte der vier Zahlen fehlt, sie ergibt sich aus den anderen.
    private static byte[] Pack(Quaternion value)
    {
        value = Quaternion.Normalize(value);
        var largest = Enumerable.Range(0, 4).MaxBy(index => Math.Abs(value[index]));
        ulong packed = 0;
        var shift = 0;
        for (var index = 0; index < 4; index++)
        {
            if (index != largest)
            {
                packed |= (ulong)Math.Round((value[index] / QuaternionRange * QuaternionSteps) + QuaternionSteps) << shift;
                shift += 12;
            }
        }

        packed |= (ulong)largest << 36 | (value[largest] < 0 ? 1UL << 38 : 0);
        return BitConverter.GetBytes(packed)[..5];
    }

    private static Quaternion Unpack(ReadOnlySpan<byte> data)
    {
        ulong packed = MemoryMarshal.Read<uint>(data) | (ulong)data[4] << 32;
        var largest = (int)(packed >> 36 & 3);
        var result = default(Quaternion);
        var (shift, rest) = (0, 1f);
        for (var index = 0; index < 4; index++)
        {
            if (index != largest)
            {
                var part = ((int)(packed >> shift & 0xFFF) - QuaternionSteps) * QuaternionRange / QuaternionSteps;
                result[index] = part;
                rest -= part * part;
                shift += 12;
            }
        }

        result[largest] = MathF.Sqrt(Math.Max(0, rest)) * ((packed >> 38 & 1) != 0 ? -1 : 1);
        return Quaternion.Normalize(result);
    }

    // Jede Kurve beginnt genau in ihrem ersten Punkt.
    private ref struct Reader(byte[] data, int start)
    {
        private int _at = start;

        private int Curve()
        {
            var last = BitConverter.ToUInt16(data, _at);
            _at += 3 + last + data[_at + 2] + 2;
            return last + 1;
        }

        private void Align() => _at = (_at + 3) / 4 * 4;

        private float Float()
        {
            _at += 4;
            return BitConverter.ToSingle(data, _at - 4);
        }

        public Vector3 Vector(byte mask, float normal)
        {
            var points = 0;
            if ((mask & 0x70) != 0)
            {
                points = Curve();
                Align();
            }

            var result = default(Vector3);
            Span<float> sizes = stackalloc float[3];
            for (var axis = 0; axis < 3; axis++)
            {
                var moves = (mask >> axis & 0x10) != 0;
                result[axis] = moves || (mask >> axis & 1) != 0 ? Float() : normal;
                sizes[axis] = moves ? Float() - result[axis] : 0;
            }

            var first = _at;
            for (var axis = 0; axis < 3; axis++)
            {
                if ((mask >> axis & 0x10) != 0)
                {
                    result[axis] += sizes[axis] * BitConverter.ToUInt16(data, first) / ushort.MaxValue;
                    first += 2;
                    _at += points * 2;
                }
            }

            Align();
            return result;
        }

        public Quaternion Rotation(byte mask)
        {
            if (mask == 0)
            {
                return Quaternion.Identity;
            }

            var points = (mask & 0xF0) != 0 ? Curve() : 1;
            var result = Unpack(data.AsSpan(_at, 5));
            _at += points * 5;
            Align();
            return result;
        }
    }
}
