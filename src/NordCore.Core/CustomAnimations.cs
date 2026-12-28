using System.Numerics;
using System.Text;
using System.Text.Json;

namespace NordCore.Core;

/// <summary>
/// Eigene Bewegungen aus der animations.json einer .skmod: eine fertige Datei, eine Bewegung aus Skyrim oder selbst geschriebene Haltungen.
/// Beschrieben in docs/skmod.md.
/// </summary>
internal static class CustomAnimations
{
    public const string FileName = "animations.json";

    private const string Character = "meshes/actors/character/";
    private const string Built = "animations/nordcore/";
    private const string Idle = "male/mt_idle";
    private const string Body = "Body";
    private const float FramesPerSecond = 30;
    private const double Longest = 60;
    private const int SkeletonParents = 24, SkeletonBones = 40;

    private static readonly string[] Known = ["id", "file", "like", "poses", "loop", "speed"];

    /// <summary>Die Körperteile, die sich in „poses“ drehen lassen. Alles daran bewegt sich mit.</summary>
    private static readonly Dictionary<string, string[]> Parts = new(StringComparer.OrdinalIgnoreCase)
    {
        [Body] = ["NPC COM [COM ]"], ["Hips"] = ["NPC Pelvis [Pelv]"], ["Belly"] = ["NPC Spine [Spn0]"], ["Chest"] = ["NPC Spine2 [Spn2]"],
        ["Neck"] = ["NPC Neck [Neck]"], ["Head"] = ["NPC Head [Head]"],
        ["RightShoulder"] = ["NPC R Clavicle [RClv]"], ["RightUpperArm"] = ["NPC R UpperArm [RUar]"], ["RightForearm"] = ["NPC R Forearm [RLar]"],
        ["RightHand"] = ["NPC R Hand [RHnd]"], ["RightFingers"] = Fingers("R"),
        ["RightThigh"] = ["NPC R Thigh [RThg]"], ["RightCalf"] = ["NPC R Calf [RClf]"], ["RightFoot"] = ["NPC R Foot [Rft ]"],
        ["LeftShoulder"] = ["NPC L Clavicle [LClv]"], ["LeftUpperArm"] = ["NPC L UpperArm [LUar]"], ["LeftForearm"] = ["NPC L Forearm [LLar]"],
        ["LeftHand"] = ["NPC L Hand [LHnd]"], ["LeftFingers"] = Fingers("L"),
        ["LeftThigh"] = ["NPC L Thigh [LThg]"], ["LeftCalf"] = ["NPC L Calf [LClf]"], ["LeftFoot"] = ["NPC L Foot [Lft ]"],
    };

    private sealed record Pose(float At, Dictionary<string, Vector3> Turns, Vector3 Move);

    private sealed record Entry(string Id, string? File, string? Like, List<Pose>? Poses, bool Loop, float Speed);

    // Vier Finger mit je drei Gliedern, ohne den Daumen.
    private static string[] Fingers(string side) =>
        [.. from finger in Enumerable.Range(1, 4) from joint in Enumerable.Range(0, 3) select $"NPC {side} Finger{finger}{joint} [{side}F{finger}{joint}]"];

    public static bool IsBuilt(string target) => target.StartsWith(Character + Built, StringComparison.OrdinalIgnoreCase);

    private static InvalidDataException Problem(string id, string text) => new($"{FileName}, „{id}“: {text}");

    /// <summary>Prüft alles, was sich ohne das Spiel prüfen lässt.</summary>
    /// <exception cref="InvalidDataException">Die Meldung nennt die Stelle und was dort hilft.</exception>
    public static void Check(byte[] json) => Read(json);

    /// <summary>Was in die Verhaltensdateien gehört.</summary>
    public static IEnumerable<Clip> ClipsOf(byte[] json, string package) =>
        Read(json).Select(entry => new Clip($"{package}_{entry.Id}", $"Animations\\nordcore\\{package}\\{entry.Id}.hkx", entry.Loop, entry.Speed));

    private static List<Entry> Read(byte[] json)
    {
        var result = new List<Entry>();
        foreach (var (id, item) in ModJson.List(json, FileName))
        {
            if (item.EnumerateObject().Select(property => property.Name).FirstOrDefault(name => !Known.Contains(name)) is { } wrong)
            {
                throw Problem(id, $"„{wrong}“ gibt es nicht. Möglich sind: {string.Join(", ", Known)}.");
            }

            string? Text(string key) => !item.TryGetProperty(key, out var value) ? null
                : value.ValueKind == JsonValueKind.String && value.GetString()!.Trim() is { Length: > 0 } text ? text : throw Problem(id, $"„{key}“ muss ein Text sein.");
            var (file, like) = (Text("file"), Text("like"));
            var poses = item.TryGetProperty("poses", out var list) ? Poses(id, list) : null;
            if ((file is null ? 0 : 1) + (like is null ? 0 : 1) + (poses is null ? 0 : 1) != 1)
            {
                throw Problem(id, "Gib genau eins davon an: „file“ (eigene Datei), „like“ (Bewegung aus Skyrim) oder „poses“ (eigene Haltungen).");
            }

            if (file is not null && !Path.GetExtension(file).Equals(".hkx", StringComparison.OrdinalIgnoreCase))
            {
                throw Problem(id, "„file“ muss eine .hkx-Datei aus dem Ordner „assets“ sein.");
            }

            var loop = item.TryGetProperty("loop", out var value1) && (value1.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? value1.GetBoolean() : throw Problem(id, "„loop“ muss true oder false sein."));
            var speed = item.TryGetProperty("speed", out var value2) ? Number(id, "speed", value2, 0.1, 10) : 1;
            result.Add(new Entry(id, file, like, poses, loop, speed));
        }

        return result;
    }

    private static float Number(string id, string key, JsonElement value, double from, double to) =>
        value.ValueKind == JsonValueKind.Number && value.GetDouble() is var number && number >= from && number <= to
            ? (float)number : throw Problem(id, $"„{key}“ muss eine Zahl zwischen {from:0.#} und {to:0.#} sein.");

    private static List<Pose> Poses(string id, JsonElement list)
    {
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() < 2 || list.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.Object))
        {
            throw Problem(id, "„poses“ muss eine Liste mit mindestens zwei Haltungen sein: [ { \"at\": 0 }, { \"at\": 1, … } ].");
        }

        var result = new List<Pose>();
        foreach (var item in list.EnumerateArray())
        {
            Vector3 Three(string key, JsonElement value, double limit) => value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 3
                ? new Vector3(Number(id, key, value[0], -limit, limit), Number(id, key, value[1], -limit, limit), Number(id, key, value[2], -limit, limit))
                : throw Problem(id, $"„{key}“ braucht drei Zahlen, zum Beispiel [90, 0, 0].");
            var at = item.TryGetProperty("at", out var time) ? Number(id, "at", time, 0, Longest) : throw Problem(id, "Jede Haltung braucht „at“, den Zeitpunkt in Sekunden.");
            if (result.Count == 0 ? at != 0 : at <= result[^1].At)
            {
                throw Problem(id, "Die erste Haltung beginnt bei „at“: 0, jede weitere später als die davor.");
            }

            var pose = new Pose(at, new Dictionary<string, Vector3>(StringComparer.OrdinalIgnoreCase), item.TryGetProperty("move", out var move) ? Three("move", move, 500) : default);
            foreach (var part in item.EnumerateObject().Where(property => property.Name is not ("at" or "move")))
            {
                if (!Parts.ContainsKey(part.Name))
                {
                    throw Problem(id, $"Den Körperteil „{part.Name}“ gibt es nicht. Möglich sind: {string.Join(", ", Parts.Keys)}.");
                }

                pose.Turns[part.Name] = Three(part.Name, part.Value, 3600);
            }

            result.Add(pose);
        }

        return result;
    }

    /// <summary>Baut alle Bewegungen.</summary>
    /// <param name="asset">Liest eine Datei aus „assets“, null wenn sie fehlt.</param>
    /// <returns>Jede Datei mit ihrem Platz unter Data.</returns>
    public static IEnumerable<(string Target, byte[] Content)> Build(byte[] json, string package, Func<string, byte[]?> asset, GameArchives archives)
    {
        foreach (var entry in Read(json))
        {
            byte[] content;
            if (entry.File is { } file)
            {
                content = asset(file) ?? throw Problem(entry.Id, $"Die Datei assets/{file} fehlt.");
                try
                {
                    content = LegacyAnimation.IsLegacy(content) ? LegacyAnimation.Convert(content) : content;
                    if (!new HavokImage(content).Objects("hkaAnimationContainer").Any())
                    {
                        throw new InvalidDataException("Sie enthält keine Bewegung.");
                    }
                }
                catch (InvalidDataException e)
                {
                    throw Problem(entry.Id, $"assets/{file} ist keine lesbare Animation. {e.Message}");
                }
            }
            else if (entry.Like is { } like)
            {
                content = archives.Read(PathOf(like)) ?? throw Problem(entry.Id, $"Die Bewegung „{like}“ gibt es in Skyrim nicht.{Similar(like, archives)}");
            }
            else
            {
                content = FromPoses(entry, archives);
            }

            yield return ($"{Character}{Built}{package}/{entry.Id}.hkx", content);
        }
    }

    private static string PathOf(string name) => $"{Character}animations/{name.Replace('\\', '/')}{(name.EndsWith(".hkx", StringComparison.OrdinalIgnoreCase) ? "" : ".hkx")}";

    private static string Similar(string name, GameArchives archives)
    {
        var folder = PathOf("")[..^".hkx".Length];
        var word = name.StartsWith("Idle", StringComparison.OrdinalIgnoreCase) && name.Length > 7 ? name[4..] : name;
        var found = archives.Under(folder).Select(path => Path.ChangeExtension(path[folder.Length..], null)).Where(path => path.Contains(word, StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => path.Length).ThenBy(path => path, StringComparer.Ordinal).Take(5).ToList();
        return found.Count == 0 ? "" : $" Ähnlich heißen: {string.Join(", ", found)}.";
    }

    private static HavokObject? Variant(HavokObject root, string type) =>
        (root.Values[0] as object?[])?.OfType<HavokObject>().Select(variant => variant.Values[2]).OfType<HavokObject>().FirstOrDefault(item => item.Type.Name == type);

    private static HavokObject? First(HavokObject from, string list) => (from.Values[SplineAnimation.Index(from, list)] as object?[])?.OfType<HavokObject>().FirstOrDefault();

    private static byte[] FromPoses(Entry entry, GameArchives archives)
    {
        InvalidDataException Unreadable() => Problem(entry.Id, "Das Skelett von Skyrim ist nicht lesbar. Lass die Spieldateien von Steam überprüfen.");
        var root = HavokPackfile.Read(archives.Read(PathOf(Idle)) ?? throw Unreadable());
        var container = Variant(root, "hkaAnimationContainer");
        var animation = container is null ? null : First(container, "animations");
        var binding = container is null ? null : First(container, "bindings");
        var skeleton = new HavokImage(archives.Read(Character + "character assets/skeleton.hkx") ?? throw Unreadable());
        // Das zweite Skelett in der Datei ist das für fallende Körper.
        var bones = skeleton.Objects("hkaSkeleton").Take(1).ToList();
        var names = bones.SelectMany(item => skeleton.Items(item + SkeletonBones, 16)).Select(bone => skeleton.Text(bone) ?? "").ToList();
        var parents = bones.SelectMany(item => skeleton.Items(item + SkeletonParents, 2)).Select(skeleton.Short).ToList();
        if (animation is null || binding is null || SplineAnimation.FirstFrame(animation) is not { } rest || names.Count != rest.Length || parents.Count != rest.Length
            || Parts.Values.SelectMany(part => part).Any(bone => !names.Contains(bone)))
        {
            throw Unreadable();
        }

        SplineAnimation.Fill(animation, Frames(entry.Poses!, rest, names, index => parents[index]), entry.Poses![^1].At);
        binding.Values[SplineAnimation.Index(binding, "floatTrackToFloatSlotIndices")] = null;
        return HavokPackfile.Write(root);
    }

    private static List<BoneTransform[]> Frames(List<Pose> poses, BoneTransform[] rest, List<string> names, Func<int, int> parentOf)
    {
        // Gedreht wird um die Achsen der ruhig stehenden Figur, nicht um die des Knochens. Die kennt niemand auswendig.
        var upright = new Quaternion[rest.Length];
        for (var bone = 0; bone < rest.Length; bone++)
        {
            upright[bone] = parentOf(bone) is >= 0 and var parent ? upright[parent] * rest[bone].Rotation : rest[bone].Rotation;
        }

        var used = poses.SelectMany(pose => pose.Turns.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(part => Parts[part].Select(bone => (Part: part, Bone: names.IndexOf(bone)))).ToList();
        var body = names.IndexOf(Parts[Body][0]);
        var count = Math.Clamp((int)MathF.Round(poses[^1].At * FramesPerSecond) + 1, 2, SplineAnimation.MostFrames);
        var frames = new List<BoneTransform[]>();
        for (var frame = 0; frame < count; frame++)
        {
            var time = poses[^1].At * frame / (count - 1);
            var next = Math.Clamp(poses.FindIndex(pose => pose.At >= time), 1, poses.Count - 1);
            var (from, to) = (poses[next - 1], poses[next]);
            var part = Math.Clamp((time - from.At) / (to.At - from.At), 0, 1);
            var eased = part * part * (3 - (2 * part));
            var bones = rest.ToArray();
            foreach (var (name, bone) in used)
            {
                var angles = Vector3.Lerp(from.Turns.GetValueOrDefault(name), to.Turns.GetValueOrDefault(name), eased) * (MathF.PI / 180);
                var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angles.Z) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, angles.Y) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, angles.X);
                var above = parentOf(bone) is >= 0 and var parent ? upright[parent] : Quaternion.Identity;
                var rotation = Quaternion.Normalize(Quaternion.Conjugate(above) * turn * above * rest[bone].Rotation);
                // Beide Vorzeichen meinen dieselbe Drehung, zwischen zwei Bildern dürfen sie aber nicht wechseln.
                bones[bone].Rotation = frame > 0 && Quaternion.Dot(rotation, frames[^1][bone].Rotation) < 0 ? -rotation : rotation;
            }

            bones[body].Position += Vector3.Lerp(from.Move, to.Move, eased);
            frames.Add(bones);
        }

        return frames;
    }
}
