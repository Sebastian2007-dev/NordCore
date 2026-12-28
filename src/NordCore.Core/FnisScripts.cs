namespace NordCore.Core;

/// <summary>
/// Mods für FNIS fragen im Spiel die Skripte „FNIS“ und „FNIS_aa“. NordCore bringt eigene mit denselben Funktionen mit, FNIS selbst braucht es dafür nicht.
/// </summary>
internal static class FnisScripts
{
    // Diese Fassung von FNIS erwarten Mods höchstens.
    private const int Major = 7, Minor = 6;

    private static readonly PapyrusName Nothing = new("::NoneVar");

    public static IEnumerable<(string File, byte[] Content)> All(AlternateMoves moves) =>
    [
        ("scripts/FNIS.pex", PapyrusScript.Write("FNIS", Version())),
        ("scripts/FNIS_aa.pex", PapyrusScript.Write("FNIS_aa", Alternatives(moves))),
    ];

    private static IEnumerable<PapyrusFunction> Version()
    {
        const string forCreatures = "abCreature";
        yield return new PapyrusFunction("IsGenerated", "Bool").Do(PapyrusCode.Return, true);
        yield return new PapyrusFunction("IsRelease", "Bool", (forCreatures, "Bool")).Do(PapyrusCode.Return, true);
        yield return new PapyrusFunction("VersionToString", "String", (forCreatures, "Bool")).Do(PapyrusCode.Return, $"V{Major}.{Minor}");
        yield return new PapyrusFunction("GetMajor", "Int", (forCreatures, "Bool")).Do(PapyrusCode.Return, Major);
        yield return new PapyrusFunction("GetMinor1", "Int", (forCreatures, "Bool")).Do(PapyrusCode.Return, Minor);
        yield return new PapyrusFunction("GetMinor2", "Int", (forCreatures, "Bool")).Do(PapyrusCode.Return, 0);
        yield return new PapyrusFunction("GetFlags", "Int", (forCreatures, "Bool")).Do(PapyrusCode.Return, 0);

        // 1, wenn diese Fassung neuer ist als die gefragte, 0 bei derselben, sonst -1.
        string[] parts = ["iCompMajor", "iCompMinor1", "iCompMinor2"];
        var compare = new PapyrusFunction("VersionCompare", "Int", (parts[0], "Int"), (parts[1], "Int"), (parts[2], "Int"), (forCreatures, "Bool"));
        var is_ = compare.Local("::temp0", "Bool");
        foreach (var (name, own) in parts.Zip([Major, Minor, 0]))
        {
            var (notNewer, same) = (new PapyrusLabel(), new PapyrusLabel());
            compare.Do(PapyrusCode.Greater, is_, own, new PapyrusName(name)).Do(PapyrusCode.JumpIfNot, is_, notNewer).Do(PapyrusCode.Return, 1)
                .Mark(notNewer).Do(PapyrusCode.Equal, is_, own, new PapyrusName(name)).Do(PapyrusCode.JumpIf, is_, same).Do(PapyrusCode.Return, -1).Mark(same);
        }

        yield return compare.Do(PapyrusCode.Return, 0);

        // Der Vorläufer von FNIS_aa. Dafür gibt es keine Bewegungen mehr, die Antwort heißt „nicht eingerichtet“.
        yield return new PapyrusFunction("set_AACondition", "Int", ("ac", "Actor"), ("AAtype", "String"), ("mod", "String"), ("AAcond", "Int"), ("AAdebug", "Int"))
            .Do(PapyrusCode.Return, -4);
    }

    private static IEnumerable<PapyrusFunction> Alternatives(AlternateMoves moves)
    {
        foreach (var (number, group) in AlternateMoves.Groups.Index())
        {
            yield return new PapyrusFunction(group, "Int").Do(PapyrusCode.Return, number);
        }

        yield return new PapyrusFunction("GetInstallationCRC", "Int").Do(PapyrusCode.Return, moves.Checksum);
        yield return FindMod(moves);
        yield return FindBase(moves);
        yield return AllBases(moves);
        yield return AllSets(moves);
        var (actor, group_, base_, number_, mod, debug) = (new PapyrusName("ac"), new PapyrusName("animGroup"), new PapyrusName("base"), new PapyrusName("number"), new PapyrusName("mod"), new PapyrusName("debugOutput"));
        var set = new PapyrusFunction("SetAnimGroup", "Bool", Parameters());
        var done = set.Local("::temp0", "Bool");
        yield return set.Do(PapyrusCode.CallStatic, new PapyrusName("FNIS_aa"), new PapyrusName("SetAnimGroupEX"), done, actor, group_, base_, number_, mod, debug, false).Do(PapyrusCode.Return, done);
        yield return Set(moves, [.. Parameters(), ("skipForce3D", "Bool")]);

        static (string, string)[] Parameters() => [("ac", "Actor"), ("animGroup", "String"), ("base", "Int"), ("number", "Int"), ("mod", "String"), ("debugOutput", "Bool")];
    }

    private static PapyrusFunction FindMod(AlternateMoves moves)
    {
        var find = new PapyrusFunction("GetAAmodID", "Int", ("myAAprefix", "String"), ("mod", "String"), ("debugOutput", "Bool"));
        var isIt = find.Local("::temp0", "Bool");
        foreach (var (number, prefix) in moves.Prefixes.Index())
        {
            var next = new PapyrusLabel();
            find.Do(PapyrusCode.Equal, isIt, new PapyrusName("myAAprefix"), prefix).Do(PapyrusCode.JumpIfNot, isIt, next).Do(PapyrusCode.Return, number).Mark(next);
        }

        return find.Do(PapyrusCode.Return, -1);
    }

    private static PapyrusFunction FindBase(AlternateMoves moves)
    {
        var find = new PapyrusFunction("GetGroupBaseValue", "Int", ("AAmodID", "Int"), ("AAgroupID", "Int"), ("mod", "String"), ("debugOutput", "Bool"));
        var isIt = find.Local("::temp0", "Bool");
        foreach (var set in moves.Sets)
        {
            var next = new PapyrusLabel();
            find.Do(PapyrusCode.Equal, isIt, new PapyrusName("AAmodID"), set.Mod).Do(PapyrusCode.JumpIfNot, isIt, next)
                .Do(PapyrusCode.Equal, isIt, new PapyrusName("AAgroupID"), set.Group).Do(PapyrusCode.JumpIfNot, isIt, next).Do(PapyrusCode.Return, set.Base).Mark(next);
        }

        return find.Do(PapyrusCode.Return, 0);
    }

    private static PapyrusFunction AllBases(AlternateMoves moves)
    {
        var find = new PapyrusFunction("GetAllGroupBaseValues", "Int[]", ("AAmodID", "Int"), ("mod", "String"), ("debugOutput", "Bool"));
        var (isIt, result) = (find.Local("::temp0", "Bool"), find.Local("::temp1", "Int[]"));
        find.Do(PapyrusCode.CreateArray, result, AlternateMoves.Groups.Count);
        foreach (var mod in moves.Sets.GroupBy(set => set.Mod))
        {
            var next = new PapyrusLabel();
            find.Do(PapyrusCode.Equal, isIt, new PapyrusName("AAmodID"), mod.Key).Do(PapyrusCode.JumpIfNot, isIt, next);
            foreach (var set in mod)
            {
                find.Do(PapyrusCode.SetItem, result, set.Group, set.Base);
            }

            find.Mark(next);
        }

        return find.Do(PapyrusCode.Return, result);
    }

    private static PapyrusFunction AllSets(AlternateMoves moves)
    {
        var find = new PapyrusFunction("GetAAsets", "None", ("nSets", "Int"), ("GroupId", "Int[]"), ("ModId", "Int[]"), ("Base", "Int[]"), ("Index", "Int[]"), ("mod", "String"), ("debugOutput", "Bool"));
        var isEnd = find.Local("::temp0", "Bool");
        var end = new PapyrusLabel();
        foreach (var (index, set) in moves.Sets.Index())
        {
            find.Do(PapyrusCode.LessOrEqual, isEnd, new PapyrusName("nSets"), index).Do(PapyrusCode.JumpIf, isEnd, end)
                .Do(PapyrusCode.SetItem, new PapyrusName("ModId"), index, set.Mod)
                .Do(PapyrusCode.SetItem, new PapyrusName("GroupId"), index, set.Group)
                .Do(PapyrusCode.SetItem, new PapyrusName("Base"), index, set.Base);
            if (index == 0 || moves.Sets[index - 1].Group != set.Group)
            {
                find.Do(PapyrusCode.SetItem, new PapyrusName("Index"), set.Group, index + 1);
            }
        }

        return find.Mark(end).Do(PapyrusCode.Return, (object?)null);
    }

    // Wählt für eine Gruppe den Ersatz. Die Auswahlpunkte in den Verhaltensdateien lesen dafür nur eine Variable.
    private static PapyrusFunction Set(AlternateMoves moves, (string, string)[] parameters)
    {
        var set = new PapyrusFunction("SetAnimGroupEX", "Bool", parameters);
        var (actor, first, number) = (new PapyrusName("ac"), new PapyrusName("base"), new PapyrusName("number"));
        var (isIt, player, nobody) = (set.Local("::temp0", "Bool"), set.Local("::temp1", "Actor"), set.Local("::temp2", "Actor"));
        var (value, name) = (set.Local("::temp3", "Int"), set.Local("::temp4", "String"));
        var (fail, other, go, apply) = (new PapyrusLabel(), new PapyrusLabel(), new PapyrusLabel(), new PapyrusLabel());
        set.Do(PapyrusCode.GreaterOrEqual, isIt, first, 0).Do(PapyrusCode.JumpIfNot, isIt, fail)
            .Do(PapyrusCode.GreaterOrEqual, isIt, number, 0).Do(PapyrusCode.JumpIfNot, isIt, fail)
            .Do(PapyrusCode.LessOrEqual, isIt, number, AlternateMoves.MostMoves - 1).Do(PapyrusCode.JumpIfNot, isIt, fail)
            .Do(PapyrusCode.Cast, nobody, null).Do(PapyrusCode.Equal, isIt, actor, nobody).Do(PapyrusCode.JumpIf, isIt, fail)
            .Do(PapyrusCode.CallStatic, new PapyrusName("Game"), new PapyrusName("GetPlayer"), player).Do(PapyrusCode.Equal, isIt, actor, player).Do(PapyrusCode.JumpIfNot, isIt, other)
            .Do(PapyrusCode.JumpIf, new PapyrusName("skipForce3D"), go).Do(PapyrusCode.CallStatic, new PapyrusName("Game"), new PapyrusName("ForceThirdPerson"), Nothing).Do(PapyrusCode.Jump, go)
            .Mark(other).Do(PapyrusCode.CallMethod, new PapyrusName("Is3DLoaded"), actor, isIt).Do(PapyrusCode.JumpIfNot, isIt, fail)
            .Mark(go).Do(PapyrusCode.Assign, value, first).Do(PapyrusCode.Greater, isIt, first, 0).Do(PapyrusCode.JumpIfNot, isIt, apply).Do(PapyrusCode.Add, value, first, number)
            .Mark(apply).Do(PapyrusCode.Join, name, AlternateMoves.Variable, new PapyrusName("animGroup"));
        Variable(name, value);
        Variable(AlternateMoves.Variable + "_crc", moves.Checksum);
        set.Do(PapyrusCode.Join, name, name, "_crc");
        Variable(name, moves.Checksum);
        return set.Do(PapyrusCode.Return, true).Mark(fail).Do(PapyrusCode.Return, false);

        void Variable(object variable, object content) => set.Do(PapyrusCode.CallMethod, new PapyrusName("SetAnimationVariableInt"), actor, Nothing, variable, content);
    }
}
