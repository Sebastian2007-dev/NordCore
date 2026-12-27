namespace NordCore.Core;

/// <summary>Eine auswählbare Stufe und die INI-Werte, die sie setzt.</summary>
public sealed record GraphicsChoice(string Name, IReadOnlyDictionary<IniKey, string> Values)
{
    public bool Matches(IniFile ini) => Values.All(pair => IniFile.SameValue(ini.Get(pair.Key), pair.Value));

    public void Apply(IniFile ini)
    {
        foreach (var (key, value) in Values)
        {
            ini.Set(key, value);
        }
    }

    // Anzeige in Auswahllisten und für Screenreader.
    public override string ToString() => Name;
}

/// <summary>Kategorien der Oberfläche in Anzeigereihenfolge.</summary>
public enum GraphicsCategory
{
    Preset,
    Image,
    Light,
    Distance,
    Effects,
}

/// <summary>Stufen stehen von niedrig nach hoch.</summary>
public sealed record GraphicsOption(GraphicsCategory Category, string Name, IReadOnlyList<GraphicsChoice> Choices)
{
    public const string On = "Ein";
    public const string Off = "Aus";

    public bool IsSwitch => Choices is [{ Name: Off }, { Name: On }];

    /// <summary>Null bedeutet: Die Werte entsprechen keiner angebotenen Stufe.</summary>
    public GraphicsChoice? Current(IniFile ini) => Choices.FirstOrDefault(choice => choice.Matches(ini));
}

/// <summary>Die Grafikoptionen des Bethesda-Launchers auf Basis von SkyrimPrefs.ini.</summary>
public sealed class GraphicsSettings
{
    private const string Display = "Display";
    private static readonly (string File, string Name)[] Presets =
        [("Low.ini", "Niedrig"), ("Medium.ini", "Mittel"), ("High.ini", "Hoch"), ("Ultra.ini", "Ultra")];

    private readonly string _prefsFile;

    private GraphicsSettings(string prefsFile, IniFile ini, IReadOnlyList<GraphicsOption> options)
    {
        _prefsFile = prefsFile;
        Ini = ini;
        Options = options;
    }

    public IniFile Ini { get; }

    public IReadOnlyList<GraphicsOption> Options { get; }

    public string BackupFile => _prefsFile + ".nordcore-backup";

    public static string SettingsFolder(GameStore store) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games",
        store == GameStore.Gog ? "Skyrim Special Edition GOG" : "Skyrim Special Edition");

    /// <summary>Beide Dateien legt der Bethesda-Launcher beim allerersten Start an.</summary>
    public static bool Exist(string settingsFolder) =>
        File.Exists(Path.Combine(settingsFolder, "Skyrim.ini"))
        && File.Exists(Path.Combine(settingsFolder, "SkyrimPrefs.ini"));

    public static GraphicsSettings Load(
        string gameFolder, string settingsFolder, IEnumerable<(int Width, int Height)> resolutions)
    {
        var prefsFile = Path.Combine(settingsFolder, "SkyrimPrefs.ini");
        var ini = IniFile.Load(prefsFile);
        var presets = Presets
            .Select(preset => new GraphicsChoice(
                preset.Name,
                IniFile.Load(Path.Combine(gameFolder, preset.File)).Entries().ToDictionary()))
            .ToList();
        return new GraphicsSettings(prefsFile, ini, CreateOptions(ini, presets, resolutions));
    }

    /// <summary>Speichert und bewahrt dabei einmalig den ursprünglichen Stand auf.</summary>
    public void Save()
    {
        if (!File.Exists(BackupFile))
        {
            File.Copy(_prefsFile, BackupFile);
        }

        Ini.Save(_prefsFile);
    }

    private static List<GraphicsOption> CreateOptions(
        IniFile ini, List<GraphicsChoice> presets, IEnumerable<(int Width, int Height)> resolutions)
    {
        var options = new List<GraphicsOption>
        {
            new(GraphicsCategory.Preset, "Gesamtqualität", presets),
            ResolutionOption(ini, resolutions),
            new(GraphicsCategory.Image, "Anzeigemodus",
            [
                Choice("Vollbild", (Display, "bFull Screen", "1")),
                Choice("Rahmenloses Fenster", (Display, "bFull Screen", "0"), (Display, "bBorderless", "1")),
                Choice("Fenster", (Display, "bFull Screen", "0"), (Display, "bBorderless", "0")),
            ]),
            new(GraphicsCategory.Image, "Kantenglättung",
            [
                Choice("Aus", (Display, "bUseTAA", "0"), (Display, "bFXAAEnabled", "0")),
                Choice("FXAA (niedrig)", (Display, "bUseTAA", "0"), (Display, "bFXAAEnabled", "1")),
                Choice("TAA (beste Qualität)", (Display, "bUseTAA", "1"), (Display, "bFXAAEnabled", "0")),
            ]),
            new(GraphicsCategory.Light, "Lichtstrahlen (Godrays)",
            [
                Choice("Aus", (Display, "bVolumetricLightingEnable", "0")),
                Choice("Niedrig", (Display, "bVolumetricLightingEnable", "1"), (Display, "iVolumetricLightingQuality", "0")),
                Choice("Mittel", (Display, "bVolumetricLightingEnable", "1"), (Display, "iVolumetricLightingQuality", "1")),
                Choice("Hoch", (Display, "bVolumetricLightingEnable", "1"), (Display, "iVolumetricLightingQuality", "2")),
            ]),
        };

        // Stufen, deren Werte aus den Preset-Dateien des Spiels stammen.
        AddTiers(GraphicsCategory.Light, "Schattenqualität", (Display, "iShadowMapResolution"), (Display, "iNumFocusShadow"));
        AddTiers(GraphicsCategory.Light, "Schattendistanz", (Display, "fShadowDistance"));
        AddTiers(GraphicsCategory.Effects, "Einschlagspuren (Decals)",
            ("Decals", "bDecals"), ("Decals", "bSkinnedDecals"), ("Decals", "uMaxDecals"),
            ("Decals", "uMaxSkinDecals"), ("Decals", "iMaxDecalsPerFrame"), ("Decals", "iMaxSkinDecalsPerFrame"));
        AddTiers(GraphicsCategory.Distance, "Landschaft",
            ("TerrainManager", "fTreeLoadDistance"), ("TerrainManager", "fBlockLevel0Distance"),
            ("TerrainManager", "fBlockLevel1Distance"), ("TerrainManager", "fBlockMaximumDistance"),
            ("TerrainManager", "fSplitDistanceMult"), ("General", "uLargeRefLODGridSize"));
        AddTiers(GraphicsCategory.Distance, "Objektdetails in der Ferne",
            (Display, "fMeshLODLevel1FadeDist"), (Display, "fMeshLODLevel2FadeDist"));
        AddTiers(GraphicsCategory.Distance, "Objekte", ("LOD", "fLODFadeOutMultObjects"));
        AddTiers(GraphicsCategory.Distance, "Figuren", ("LOD", "fLODFadeOutMultActors"));
        AddTiers(GraphicsCategory.Distance, "Gegenstände", ("LOD", "fLODFadeOutMultItems"));
        AddTiers(GraphicsCategory.Distance, "Gras", ("Grass", "fGrassStartFadeDistance"));

        AddSwitch(GraphicsCategory.Light, "Spiegelungen", Display, "bScreenSpaceReflectionEnabled");
        AddSwitch(GraphicsCategory.Light, "Umgebungsverdeckung (SAO)", Display, "bSAOEnable");
        AddSwitch(GraphicsCategory.Effects, "Tiefenunschärfe", "Imagespace", "bDoDepthOfField");
        AddSwitch(GraphicsCategory.Effects, "Linsenreflexionen", "Imagespace", "bLensFlare");
        AddSwitch(GraphicsCategory.Effects, "Kein Regen unter Dächern", Display, "bUsePrecipitationOcclusion");
        AddSwitch(GraphicsCategory.Effects, "Verbesserter Schnee", Display, "bEnableImprovedSnow");
        AddSwitch(GraphicsCategory.Effects, "Glitzernder Schnee", Display, "bToggleSparkles");
        AddSwitch(GraphicsCategory.Effects, "64-Bit-Renderziele", Display, "bUse64bitsHDRRenderTarget");
        return options;

        void AddSwitch(GraphicsCategory category, string name, string section, string key) => options.Add(new(category, name,
        [
            Choice(GraphicsOption.Off, (section, key, "0")),
            Choice(GraphicsOption.On, (section, key, "1")),
        ]));

        void AddTiers(GraphicsCategory category, string name, params (string Section, string Key)[] keys)
        {
            var tiers = presets
                .Select(preset => new GraphicsChoice(preset.Name, preset.Values
                    .Where(pair => keys.Any(key => SameKey(pair.Key, key)))
                    .ToDictionary()))
                .Where(tier => tier.Values.Count == keys.Length)
                // Presets mit gleichen Werten werden zu einer Stufe, etwa "Niedrig / Mittel".
                .GroupBy(tier => string.Join('|', tier.Values.OrderBy(pair => pair.Key.Key).Select(pair => pair.Value)))
                .Select(group => group.First() with { Name = string.Join(" / ", group.Select(tier => tier.Name)) })
                .ToList();
            if (tiers.Count > 0)
            {
                options.Add(new(category, name, tiers));
            }
        }
    }

    private static GraphicsOption ResolutionOption(IniFile ini, IEnumerable<(int Width, int Height)> resolutions)
    {
        var all = resolutions.ToHashSet();
        if (int.TryParse(ini.Get(new(Display, "iSize W")), out var width)
            && int.TryParse(ini.Get(new(Display, "iSize H")), out var height))
        {
            all.Add((width, height));
        }

        return new(GraphicsCategory.Image, "Auflösung", all
            .OrderByDescending(size => size.Width).ThenByDescending(size => size.Height)
            .Select(size => Choice($"{size.Width} × {size.Height}",
                (Display, "iSize W", $"{size.Width}"), (Display, "iSize H", $"{size.Height}")))
            .ToList());
    }

    private static bool SameKey(IniKey a, (string Section, string Key) b) =>
        a.Section.Equals(b.Section, StringComparison.OrdinalIgnoreCase)
        && a.Key.Equals(b.Key, StringComparison.OrdinalIgnoreCase);

    private static GraphicsChoice Choice(string name, params (string Section, string Key, string Value)[] values) =>
        new(name, values.ToDictionary(value => new IniKey(value.Section, value.Key), value => value.Value));
}
