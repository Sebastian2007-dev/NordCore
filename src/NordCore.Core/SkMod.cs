using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace NordCore.Core;

/// <summary>Die Angaben aus der mod.json einer .skmod-Datei.</summary>
/// <param name="Needs">„skse“, ein Plugin wie „SkyUI_SE.esp“ oder die Kennung einer anderen .skmod.</param>
public sealed record SkModInfo(string Id, string? Description, List<string> Needs)
{
    public bool NeedsSkse => Needs.Contains(SkMod.SkseNeed, StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// NordCores eigenes Mod-Format: ein ZIP-Archiv mit mod.json, icon.png, data/ für Skyrim, scripts/, effects/, shaders/ und assets/ für NordCore, renderer/ für den Spielordner.
/// Aufbau und Beispiele stehen in docs/skmod.md.
/// </summary>
public static class SkMod
{
    public const string Extension = ".skmod";
    public const int Format = 1;
    public const string SkseNeed = "skse";

    private const string Manifest = "mod.json";
    private const string Icon = "icon.png";
    private const string DataFolder = "data/";
    private const string ScriptFolder = "scripts/";
    private const string EffectFolder = "effects/";
    private const string ShaderFolder = "shaders/";
    private const string EffectType = ".hlsl";
    private const string AssetFolder = "assets/";
    private const string Installed = "NordCore/Mods/";
    private const int MaxManifest = 1024 * 1024;

    // Die Endung gehört NordCore. Ist sie schon anders vergeben, bleibt sie unberührt.
    private const string ProgramId = "NordCore.skmod";

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static bool IsPackage(string file) => Path.GetExtension(file).Equals(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Enthält Skripte, Bildeffekte oder Shader und braucht deshalb NordCores Teil im Spiel.</summary>
    public static bool HasScripts(IEnumerable<string> targets) => targets.Any(file => file.StartsWith(Installed, StringComparison.OrdinalIgnoreCase)
        && (file.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) || file.EndsWith(EffectType, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Der Ort des Bildes unter Data oder null.</summary>
    public static string? IconOf(Mod mod) => mod.Package is { } package
        ? mod.Files.Find(file => file.Equals($"{Installed}{package.Id}/{Icon}", StringComparison.OrdinalIgnoreCase)) : null;

    /// <summary>Liest eine .skmod-Datei. Null, wenn es ein gewöhnliches Archiv ist.</summary>
    internal static ModAnalysis? Read(ModArchive archive)
    {
        var manifest = archive.Files.FirstOrDefault(file => file.Path.Equals(Manifest, StringComparison.OrdinalIgnoreCase));
        var name = Path.GetFileNameWithoutExtension(archive.FullPath);
        ModAnalysis Refuse(string problem) => new(name, null, null, problem, [], [], []);

        if (manifest is null)
        {
            return IsPackage(archive.FullPath) ? Refuse("In dieser .skmod fehlt die Datei mod.json. Sie muss ganz oben im Archiv liegen, nicht in einem Unterordner.") : null;
        }

        if (manifest.Size > MaxManifest)
        {
            return IsPackage(archive.FullPath) ? Refuse("Die mod.json ist zu groß.") : null;
        }

        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(Encoding.UTF8.GetString(archive.Read(manifest.Path)).TrimStart('\uFEFF'));
            root = document.RootElement.Clone();
        }
        catch (JsonException e)
        {
            return IsPackage(archive.FullPath) ? Refuse($"Die mod.json ist fehlerhaft, Zeile {e.LineNumber + 1}. Oft fehlt dort oder davor ein Komma oder ein Anführungszeichen.") : null;
        }

        // Auch andere Mods haben manchmal eine mod.json. Erst „skmod“ macht sie zu unserer.
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("skmod", out var format))
        {
            return IsPackage(archive.FullPath) ? Refuse("In der mod.json fehlt die Angabe \"skmod\": 1.") : null;
        }

        if (format.ValueKind != JsonValueKind.Number || !format.TryGetInt32(out var number) || number < 1)
        {
            return Refuse("Die Angabe „skmod“ in der mod.json muss eine Zahl sein, zurzeit 1.");
        }

        if (number > Format)
        {
            return Refuse("Diese Mod wurde für eine neuere Ausgabe von NordCore gemacht.");
        }

        string? Text(string key, int limit) => root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            && value.GetString()!.Trim() is { Length: > 0 } text ? text[..Math.Min(text.Length, limit)] : null;

        if (Text("id", 65) is not { } id || !IsId(id))
        {
            return Refuse("In der mod.json fehlt eine gültige „id“. Erlaubt sind Kleinbuchstaben, Ziffern und Bindestriche, zum Beispiel \"mein-erster-mod\".");
        }

        if (Text("name", 200) is not { } title)
        {
            return Refuse("In der mod.json fehlt der „name“ der Mod.");
        }

        name = title;
        try
        {
            ModSettings.Read(root);
        }
        catch (InvalidDataException e)
        {
            return Refuse(e.Message);
        }

        var needs = new List<string>();
        if (root.TryGetProperty("needs", out var wanted))
        {
            if (wanted.ValueKind != JsonValueKind.Array || wanted.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String))
            {
                return Refuse("Die Angabe „needs“ in der mod.json muss eine Liste sein, zum Beispiel [\"skse\", \"SkyUI_SE.esp\"].");
            }

            needs = wanted.EnumerateArray().Select(item => item.GetString()!.Trim()).Where(item => item.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        var files = new List<ModFile>();
        var skipped = new List<string>();
        foreach (var file in archive.Files)
        {
            if (TargetOf(file.Path, id) is { } target)
            {
                files.Add(new ModFile(file.Path, target, file.Size));
            }
            else
            {
                skipped.Add(file.Path);
            }
        }

        if (files.All(file => file.Source.Equals(Manifest, StringComparison.OrdinalIgnoreCase) || file.Source.Equals(Icon, StringComparison.OrdinalIgnoreCase)))
        {
            return Refuse("Die Mod ist leer. Dateien für Skyrim gehören in den Ordner „data“, Skripte in „scripts“, Bildeffekte in „effects“, Shader in „shaders“, eigene Gegenstände in die items.json, eigene Bewegungen in die animations.json, eigene Welten in die worlds.json, ein eigener Renderer in „renderer“.");
        }

        foreach (var (list, check) in new (string, Action<byte[]>)[] { (CustomItems.FileName, CustomItems.Check), (CustomWorlds.FileName, CustomWorlds.Check) })
        {
            if (files.Find(file => file.Source.Equals(list, StringComparison.OrdinalIgnoreCase)) is not { } items)
            {
                continue;
            }

            if (items.Size > MaxManifest)
            {
                return Refuse($"Die {list} ist zu groß.");
            }

            if (files.Exists(file => file.Target.Equals(CustomItems.PluginOf(id), StringComparison.OrdinalIgnoreCase)))
            {
                return Refuse($"Die Datei data/{CustomItems.PluginOf(id)} ist im Weg. So heißt schon das Plugin, das NordCore aus der {list} baut.");
            }

            try
            {
                check(archive.Read(items.Source));
            }
            catch (InvalidDataException e)
            {
                return Refuse(e.Message);
            }
        }

        if (files.Find(file => file.Source.Equals(CustomAnimations.FileName, StringComparison.OrdinalIgnoreCase)) is { } animations)
        {
            if (animations.Size > MaxManifest)
            {
                return Refuse($"Die {CustomAnimations.FileName} ist zu groß.");
            }

            try
            {
                CustomAnimations.Check(archive.Read(animations.Source));
            }
            catch (InvalidDataException e)
            {
                return Refuse(e.Message);
            }
        }

        var renderer = files.Where(file => file.Source.StartsWith(Renderer.Folder, StringComparison.OrdinalIgnoreCase)).ToList();
        if (renderer.Count > 0 && Renderer.ProblemOf(renderer.ConvertAll<(string, Func<byte[]>)>(file => (file.Target, () => archive.Read(file.Source)))) is { } wrong)
        {
            return Refuse(wrong);
        }

        var hints = files.Any(file => file.Source.StartsWith(ScriptFolder, StringComparison.OrdinalIgnoreCase))
            && !files.Any(file => file.Source.Equals(ScriptFolder + "main.lua", StringComparison.OrdinalIgnoreCase))
            ? new List<string> { "Die Mod hat Skripte, aber keine scripts/main.lua. Damit beginnt NordCore, die Skripte laufen also nicht." } : [];
        if (renderer.Count > 0)
        {
            hints.Add("Diese Mod ersetzt den Renderer von Skyrim durch eigenen Programmcode. Importiere sie nur, wenn du der Quelle vertraust.");
        }

        return new ModAnalysis(name, Text("version", 50), Text("author", 200), null, files, skipped, hints)
        {
            Package = new SkModInfo(id, Text("description", 2000), needs),
        };
    }

    /// <summary>Hier liest der Spielteil, was der Spieler an den Einstellungen geändert hat.</summary>
    internal const string SettingsTarget = Installed + "settings.json";

    /// <summary>Der Ort der mod.json unter Data oder null.</summary>
    internal static string? ManifestOf(Mod mod) => mod.Package is { } package
        ? mod.Files.Find(file => file.Equals($"{Installed}{package.Id}/{Manifest}", StringComparison.OrdinalIgnoreCase)) : null;

    /// <summary>Wo die eigenen Bilder und Modelle dieser Mod unter Data liegen.</summary>
    internal static string AssetsOf(string id) => $"{Installed}{id}/{AssetFolder}".TrimEnd('/');

    /// <summary>Wo die Gegenstände dieser Mod unter Data liegen.</summary>
    internal static string ItemsOf(string id) => $"{Installed}{id}/{CustomItems.FileName}";

    /// <summary>Wo die Welten dieser Mod unter Data liegen.</summary>
    internal static string WorldsOf(string id) => $"{Installed}{id}/{CustomWorlds.FileName}";

    /// <summary>Wo die Bewegungen dieser Mod unter Data liegen.</summary>
    internal static string AnimationsOf(string id) => $"{Installed}{id}/{CustomAnimations.FileName}";

    private static bool IsId(string id) => Regex.IsMatch(id, "^[a-z0-9]+(-[a-z0-9]+)*$") && id.Length <= 64;

    // Aus Skyrims eigenen Dateien gebaut. Weitergegeben wird nur die Beschreibung, daraus entsteht es überall neu.
    private static bool IsBuilt(string target) => ItemLooks.IsBuilt(target) || CustomAnimations.IsBuilt(target);

    private static string? TargetOf(string path, string id)
    {
        if (path.StartsWith(DataFolder, StringComparison.OrdinalIgnoreCase))
        {
            // Der Ordner NordCore gehört den Skripten. Sonst könnte eine Mod die einer anderen austauschen.
            var target = path[DataFolder.Length..];
            return ModAnalysis.IsAllowed(target) && !target.StartsWith("NordCore/", StringComparison.OrdinalIgnoreCase)
                && !target.Equals("SKSE/Plugins/NordCore.dll", StringComparison.OrdinalIgnoreCase) && !IsBuilt(target) ? target : null;
        }

        if (path.StartsWith(AssetFolder, StringComparison.OrdinalIgnoreCase))
        {
            return ImageTexture.IsImage(path) || Path.GetExtension(path).ToLowerInvariant() is ".obj" or ".hkx" ? $"{Installed}{id}/{AssetFolder}{path[AssetFolder.Length..]}" : null;
        }

        if (path.StartsWith(ScriptFolder, StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetExtension(path).Equals(".lua", StringComparison.OrdinalIgnoreCase) ? $"{Installed}{id}/{path[ScriptFolder.Length..]}" : null;
        }

        foreach (var folder in new[] { EffectFolder, ShaderFolder })
        {
            if (path.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
            {
                // Unterordner beachtet der Spielteil nicht.
                var name = path[folder.Length..];
                return !name.Contains('/') && Path.GetExtension(name).Equals(EffectType, StringComparison.OrdinalIgnoreCase) ? $"{Installed}{id}/{folder}{name}" : null;
            }
        }

        if (path.StartsWith(Renderer.Folder, StringComparison.OrdinalIgnoreCase))
        {
            return Renderer.TargetOf(path[Renderer.Folder.Length..]);
        }

        return path.Equals(Manifest, StringComparison.OrdinalIgnoreCase) ? $"{Installed}{id}/{Manifest}"
            : path.Equals(Icon, StringComparison.OrdinalIgnoreCase) ? $"{Installed}{id}/{Icon}"
            : path.Equals(CustomItems.FileName, StringComparison.OrdinalIgnoreCase) ? ItemsOf(id)
            : path.Equals(CustomWorlds.FileName, StringComparison.OrdinalIgnoreCase) ? WorldsOf(id)
            : path.Equals(CustomAnimations.FileName, StringComparison.OrdinalIgnoreCase) ? AnimationsOf(id) : null;
    }

    /// <summary>Warum sich diese Mod nicht als .skmod speichern lässt, sonst null.</summary>
    public static string? CannotCreate(Mod mod) =>
        mod.IsTool ? "Werkzeuge wie SKSE und ENB lassen sich nicht umwandeln."
        : !mod.IsRenderer && mod.Files.Any(file => file.StartsWith(Skse.GameFolderPrefix, StringComparison.OrdinalIgnoreCase))
            ? "Diese Mod legt Dateien neben SkyrimSE.exe ab, das kann eine .skmod nicht." : null;

    /// <summary>Packt eine importierte Mod als .skmod. Bei einem Fehler bleibt eine vorhandene Datei unverändert.</summary>
    internal static void Create(Mod mod, Func<string, string> fileOf, string target)
    {
        if (CannotCreate(mod) is { } problem)
        {
            throw new InvalidDataException(problem);
        }

        var own = mod.Package is { } package ? $"{Installed}{package.Id}/" : null;
        var temp = target + ".nordcore-tmp";
        try
        {
            using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                if (own is null)
                {
                    var manifest = new Dictionary<string, object> { ["skmod"] = Format, ["id"] = IdFrom(mod), ["name"] = mod.Name };
                    void Add(string key, string? value)
                    {
                        if (value is not null)
                        {
                            manifest[key] = value;
                        }
                    }

                    Add("version", mod.Version);
                    Add("author", mod.Author);
                    if (mod.NeedsSkse)
                    {
                        manifest["needs"] = new[] { SkseNeed };
                    }

                    using var stream = archive.CreateEntry(Manifest).Open();
                    JsonSerializer.Serialize(stream, manifest, WriteOptions);
                }

                // Das gebaute Plugin enthält Teile von Skyrim. Weitergegeben wird nur die Beschreibung, daraus entsteht es überall neu.
                var built = mod.Package is { } info && mod.Files.Any(file => file.Equals(ItemsOf(info.Id), StringComparison.OrdinalIgnoreCase) || file.Equals(WorldsOf(info.Id), StringComparison.OrdinalIgnoreCase)) ? CustomItems.PluginOf(info.Id) : null;
                var worlds = mod.Package is { } from && mod.Files.FirstOrDefault(file => file.Equals(WorldsOf(from.Id), StringComparison.OrdinalIgnoreCase)) is { } list
                    ? CustomWorlds.Ids(File.ReadAllBytes(fileOf(list))).ToList() : [];
                foreach (var file in mod.Files.Where(file => !file.Equals(built, StringComparison.OrdinalIgnoreCase) && !IsBuilt(file) && !WorldDistance.IsBuilt(file, worlds)))
                {
                    var path = mod.IsRenderer && file.StartsWith(Skse.GameFolderPrefix, StringComparison.OrdinalIgnoreCase) ? Renderer.Folder + file[Skse.GameFolderPrefix.Length..]
                        : own is null || !file.StartsWith(own, StringComparison.OrdinalIgnoreCase) ? DataFolder + file
                        : file[own.Length..] is var name && (name.Equals(Manifest, StringComparison.OrdinalIgnoreCase) || name.Equals(Icon, StringComparison.OrdinalIgnoreCase)
                            || name.Equals(CustomItems.FileName, StringComparison.OrdinalIgnoreCase)
                            || name.Equals(CustomWorlds.FileName, StringComparison.OrdinalIgnoreCase)
                            || name.Equals(CustomAnimations.FileName, StringComparison.OrdinalIgnoreCase) || name.StartsWith(AssetFolder, StringComparison.OrdinalIgnoreCase)
                            || name.EndsWith(EffectType, StringComparison.OrdinalIgnoreCase))
                            ? name : ScriptFolder + name;
                    archive.CreateEntryFromFile(fileOf(file), path);
                }
            }

            File.Move(temp, target, overwrite: true);
            Log.Write($"Als .skmod gespeichert: {mod.Name}");
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private static string IdFrom(Mod mod)
    {
        var plain = mod.Name.ToLowerInvariant().Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss").Replace("'", "");
        var id = Regex.Replace(plain, "[^a-z0-9]+", "-").Trim('-');
        id = id[..Math.Min(id.Length, 60)].Trim('-');
        return id.Length == 0 ? $"mod-{mod.Id}" : id;
    }

    /// <summary>Ein Doppelklick auf eine .skmod öffnet NordCore.</summary>
    /// <param name="root">Nur für Tests eine andere Stelle in der Registrierung.</param>
    public static void Register(string program, string root = @"Software\Classes\")
    {
        try
        {
            using var extension = Registry.CurrentUser.CreateSubKey(root + Extension);
            if (extension.GetValue(null) is string { Length: > 0 } owner && owner != ProgramId)
            {
                return;
            }

            void Set(string path, string value)
            {
                using var key = Registry.CurrentUser.CreateSubKey(root + ProgramId + path);
                if (key.GetValue(null) as string != value)
                {
                    key.SetValue(null, value);
                }
            }

            Set("", "NordCore-Mod");
            Set(@"\DefaultIcon", $"\"{program}\",0");
            Set(@"\shell\open\command", $"\"{program}\" \"%1\"");
            extension.SetValue(null, ProgramId);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Write($"Endung .skmod nicht angemeldet: {e.Message}");
        }
    }
}
