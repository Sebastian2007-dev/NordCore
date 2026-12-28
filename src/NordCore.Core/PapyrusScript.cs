using System.Buffers.Binary;
using System.Text;

namespace NordCore.Core;

/// <summary>Die Befehle, die NordCore in Skripten verwendet. Die Zahlen gibt Skyrim vor.</summary>
internal enum PapyrusCode : byte
{
    Add = 1, Cast = 0xE, Assign = 0xD, Equal = 0xF, Greater = 0x12, GreaterOrEqual = 0x13, LessOrEqual = 0x11,
    Jump = 0x14, JumpIf = 0x15, JumpIfNot = 0x16, CallMethod = 0x17, CallStatic = 0x19, Return = 0x1A, Join = 0x1B,
    CreateArray = 0x1E, SetItem = 0x21,
}

/// <summary>Der Name einer Variable, damit er sich von einem Text unterscheidet.</summary>
internal readonly record struct PapyrusName(string Text);

/// <summary>Eine Stelle, zu der ein Sprung führt.</summary>
internal sealed class PapyrusLabel
{
    public int At { get; set; } = -1;
}

/// <summary>Eine Funktion, die ohne Objekt aufgerufen wird.</summary>
internal sealed class PapyrusFunction(string name, string result, params (string Name, string Type)[] parameters)
{
    private readonly List<(PapyrusCode Code, object?[] Values)> _steps = [];

    public string Name { get; } = name;

    public string Result { get; } = result;

    public IReadOnlyList<(string Name, string Type)> Parameters { get; } = parameters;

    public List<(string Name, string Type)> Locals { get; } = [("::NoneVar", "None")];

    public IReadOnlyList<(PapyrusCode Code, object?[] Values)> Steps => _steps;

    public PapyrusName Local(string name, string type)
    {
        Locals.Add((name, type));
        return new PapyrusName(name);
    }

    public PapyrusFunction Do(PapyrusCode code, params object?[] values)
    {
        _steps.Add((code, values));
        return this;
    }

    public PapyrusFunction Mark(PapyrusLabel label)
    {
        label.At = _steps.Count;
        return this;
    }
}

/// <summary>Schreibt fertige Skripte (.pex) für Skyrim, ganz ohne Creation Kit.</summary>
internal static class PapyrusScript
{
    private const uint Magic = 0xFA57C0DE;
    private const byte Hidden = 0, Conditional = 1;

    public static byte[] Write(string name, IEnumerable<PapyrusFunction> functions)
    {
        var texts = new Dictionary<string, ushort>(StringComparer.Ordinal);
        var body = new MemoryStream();
        Text(name);
        var sizeAt = body.Position;
        Whole(0);
        Text("");
        Text("");
        Whole(1 << Hidden);
        // Kein automatischer Zustand, keine Variablen, keine Eigenschaften, nur der leere Zustand.
        Text("");
        Short(0);
        Short(0);
        Short(1);
        Text("");
        var state = new PapyrusName("::State");
        var all = functions.Select(function => (function, IsGlobal: true)).Concat(
        [
            // Diese beiden ergänzt auch der echte Übersetzer in jedem Skript.
            (new PapyrusFunction("GetState", "String").Do(PapyrusCode.Return, state), false),
            (new PapyrusFunction("GotoState", "None", ("newState", "String"))
                .Do(PapyrusCode.CallMethod, new PapyrusName("onEndState"), new PapyrusName("self"), new PapyrusName("::NoneVar"))
                .Do(PapyrusCode.Assign, state, new PapyrusName("newState"))
                .Do(PapyrusCode.CallMethod, new PapyrusName("onBeginState"), new PapyrusName("self"), new PapyrusName("::NoneVar")), false),
        ]).ToList();
        Short(all.Count);
        foreach (var (function, isGlobal) in all)
        {
            Text(function.Name);
            Text(function.Result);
            Text("");
            Whole(0);
            body.WriteByte(isGlobal ? (byte)1 : (byte)0);
            foreach (var list in new[] { function.Parameters, function.Locals })
            {
                Short(list.Count);
                foreach (var (item, type) in list)
                {
                    Text(item);
                    Text(type);
                }
            }

            Short(function.Steps.Count);
            foreach (var (index, (code, values)) in function.Steps.Index())
            {
                body.WriteByte((byte)code);
                // Hinter Funktion, Objekt und Ergebnis steht bei Aufrufen, wie viele Werte folgen.
                var isCall = code is PapyrusCode.CallMethod or PapyrusCode.CallStatic;
                foreach (var value in isCall ? [.. values[..3], values.Length - 3, .. values[3..]] : values)
                {
                    Value(value, index);
                }
            }
        }

        var size = (int)(body.Length - sizeAt);
        body.Position = sizeAt;
        Whole(size);

        var content = body.ToArray();
        body = new MemoryStream();
        Whole(unchecked((int)Magic));
        body.Write([3, 2]);
        Short(1);
        // Kein Datum: Dieselben Mods sollen dieselbe Datei ergeben.
        body.Write(new byte[8]);
        Line(name + ".psc");
        Line("");
        Line("");
        var (hidden, conditional) = (Number("hidden"), Number("conditional"));
        Short(texts.Count);
        foreach (var text in texts.Keys)
        {
            Line(text);
        }

        // Ohne Angaben zur Fehlersuche.
        body.WriteByte(0);
        Short(2);
        Short(hidden);
        body.WriteByte(Hidden);
        Short(conditional);
        body.WriteByte(Conditional);
        Short(1);
        body.Write(content);
        return body.ToArray();

        void Value(object? value, int index)
        {
            switch (value)
            {
                case null:
                    body.WriteByte(0);
                    break;
                case PapyrusName item:
                    body.WriteByte(1);
                    Text(item.Text);
                    break;
                case string text:
                    body.WriteByte(2);
                    Text(text);
                    break;
                case int number:
                    body.WriteByte(3);
                    Whole(number);
                    break;
                case bool isTrue:
                    body.Write([5, isTrue ? (byte)1 : (byte)0]);
                    break;
                case PapyrusLabel { At: >= 0 and var at }:
                    body.WriteByte(3);
                    Whole(at - index);
                    break;
                default:
                    throw new InvalidOperationException("Diesen Wert kennt Papyrus nicht.");
            }
        }

        ushort Number(string text)
        {
            if (!texts.TryGetValue(text, out var number))
            {
                texts.Add(text, number = checked((ushort)texts.Count));
            }

            return number;
        }

        void Text(string text) => Short(Number(text));

        void Line(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            Short(bytes.Length);
            body.Write(bytes);
        }

        void Short(int value)
        {
            Span<byte> buffer = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(buffer, checked((ushort)value));
            body.Write(buffer);
        }

        void Whole(int value)
        {
            Span<byte> buffer = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(buffer, value);
            body.Write(buffer);
        }
    }
}
