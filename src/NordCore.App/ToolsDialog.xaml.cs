using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Programme, die Mods erst möglich machen. Sie werden hier eingerichtet und laufen sonst von selbst.</summary>
public partial class ToolsDialog : ManagerDialog
{
    /// <param name="Mod">Nur bei Werkzeugen, die je Profil an- und ausgeschaltet werden.</param>
    /// <param name="Action">Beschriftung und Aufgabe des Hauptknopfs, null ohne Knopf.</param>
    private sealed record Tool(
        string Name, string Source, string Purpose, string Status, bool NeedsAttention, IReadOnlyList<string> Hints,
        (string Label, Action Run)? Action = null, ModEntry? Mod = null);

    private IReadOnlyList<Tool> _tools = [];

    public ToolsDialog(ModManager manager, string profileName)
        : base(manager)
    {
        InitializeComponent();
        ProfileText.Text = profileName;
        ShowState(null);
        ContentRendered += (_, _) => Refresh();
    }

    protected override TextBlock ErrorBlock => ErrorText;

    private Tool Selected => _tools[ToolList.SelectedIndex];

    protected override void ShowState(string? selectedId)
    {
        var selected = Math.Max(0, ToolList.SelectedIndex);
        _tools = [SkseTool(), AddressTool(), OrderTool(), BodyTool(), AnimationTool(), EnbTool(), SavesTool(), ReportTool()];
        ToolList.Items.Clear();
        foreach (var tool in _tools)
        {
            var item = new StackPanel();
            item.Children.Add(new TextBlock { Text = tool.Name });
            item.Children.Add(new TextBlock
            {
                Text = tool.Status,
                FontSize = 16,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 250,
                Foreground = (Brush)FindResource(tool.NeedsAttention ? "WarningBrush" : tool.Mod is { Enabled: false } ? "MutedBrush" : "IceBrush"),
            });
            var entry = new ListBoxItem { Content = item };
            AutomationProperties.SetName(entry, $"{tool.Name}, {tool.Status}");
            ToolList.Items.Add(entry);
        }

        ToolList.SelectedIndex = selected;
    }

    private Tool SkseTool()
    {
        var fitting = Manager.ActiveSkse ?? Manager.FittingSkse;
        var entry = Manager.Mods.LastOrDefault(item => item.Enabled && item.Mod.IsSkse)
            ?? Manager.Mods.LastOrDefault(item => item.Mod.Id == fitting?.Id)
            ?? Manager.Mods.LastOrDefault(item => item.Mod.IsSkse);
        var needed = Manager.ActiveSkse is null && Manager.Mods.Any(item => item.Enabled && item.Mod.NeedsSkse);
        var hints = new List<string>();
        if (entry is not null && fitting is null)
        {
            hints.Add($"Diese Version passt nicht zu Skyrim {Manager.GameVersion?.ToString(3)}. Richte die passende ein.");
        }

        if (needed)
        {
            hints.Add("Mindestens eine deiner aktiven Mods braucht SKSE.");
        }

        return new Tool(
            "SKSE", SourceOf(entry, "Skyrim Script Extender"), "Erweitert Skyrim um Funktionen, ohne die viele Mods nicht laufen. NordCore startet das Spiel damit, sobald es aktiv ist.",
            StatusOf(entry), needed || (entry is not null && fitting is null), hints,
            fitting is null ? ("Einrichten", () => ImportFrom(DownloadDialog.ForSkse(Manager.GameVersion))) : null, entry);
    }

    private Tool AddressTool()
    {
        var fitting = Manager.FittingAddressLibrary;
        var entry = Manager.Mods.LastOrDefault(item => item.Enabled && item.Mod.IsAddressLibrary)
            ?? Manager.Mods.LastOrDefault(item => item.Mod.Id == fitting?.Id)
            ?? Manager.Mods.LastOrDefault(item => item.Mod.IsAddressLibrary);
        var missing = Manager.MissingAddressLibrary;
        var hints = new List<string>();
        if (entry is not null && !AddressLibrary.Fits(entry.Mod.Files, Manager.GameVersion))
        {
            hints.Add($"Diese Ausgabe kennt Skyrim {Manager.GameVersion?.ToString(3)} noch nicht. "
                + (fitting is null ? "Richte eine neuere ein." : $"„{fitting.Name}“ passt und ist schon importiert. Entferne diese hier."));
        }

        if (missing.Count > 0)
        {
            hints.Add($"Ohne sie laufen diese Mods nicht: {string.Join(", ", missing.Select(mod => mod.Name))}");
        }

        return new Tool(
            "Address Library", SourceOf(entry, "Von meh321"), "Sagt SKSE-Mods, wo sie in deiner Skyrim-Version etwas finden. Nach einem Update von Skyrim brauchst du meist eine neue Ausgabe.",
            entry is null && Manager.HasAddressLibrary ? "Vorhanden" : entry is null && missing.Count == 0 ? "Nicht nötig" : StatusOf(entry), hints.Count > 0, hints,
            fitting is null && !Manager.HasAddressLibrary ? ("Einrichten", () => ImportFrom(DownloadDialog.ForAddressLibrary(Manager.GameVersion))) : null, entry);
    }

    private Tool EnbTool()
    {
        var entry = Manager.Mods.LastOrDefault(item => item.Enabled && item.Mod.IsEnb) ?? Manager.Mods.LastOrDefault(item => item.Mod.IsEnb);
        var hints = new List<string>();
        if (entry is { Enabled: true } && !Manager.HasEnbPreset)
        {
            hints.Add("ENB allein sieht unfertig aus. Importiere unter „Mods“ dazu ein ENB-Preset, zum Beispiel von Nexus.");
        }

        if (entry is { Enabled: true } && Manager.EnbNeedsRenderTargets)
        {
            hints.Add("Schalte in den Grafikoptionen unter „Effekte“ die „64-Bit-Renderziele“ ein, sonst stimmen die Farben nicht.");
        }

        return new Tool(
            "ENB", SourceOf(entry, "ENBSeries von Boris Vorontsov"), "Verändert Licht und Farben. Das kostet viel Grafikleistung und ist für keine Mod nötig.",
            StatusOf(entry), hints.Count > 0, hints, entry is null ? ("Einrichten", () => ImportFrom(DownloadDialog.ForEnb())) : null, entry);
    }

    private Tool BodyTool()
    {
        const string name = "BodySlide";
        const string purpose = "Baut Körper und Kleidung in der Form, die du wählst. So passt beides zusammen und nichts fehlt im Spiel.";
        var installed = Manager.BodyTool is { IsInstalled: true };
        var source = installed ? $"Version {Manager.BodyTool!.Version}" : "Körperform";
        if (!Manager.NeedsBodies && !Manager.HasBodies)
        {
            return new Tool(name, source, purpose, installed ? "Bereit" : "Nicht nötig", false,
                [], installed ? null : ("Einrichten", InstallBodySlide));
        }

        if (!Manager.HasBodies)
        {
            return new Tool(name, source, purpose, "Körper CBBE fehlt", true,
                ["Mindestens eine deiner Mods baut auf dem Körper CBBE auf. Er ist eine eigene Mod und hier noch nicht aktiv."], ("Körper einrichten", AddBody));
        }

        if (!installed)
        {
            return new Tool(name, source, purpose, "Nicht eingerichtet", true, ["Deine Körper-Mods brauchen BodySlide."], ("Einrichten", InstallBodySlide));
        }

        var hints = new List<string>();
        if (Manager.Body is null)
        {
            hints.Add("Wähle eine Körperform, sonst können Modelle im Spiel fehlen oder nicht zum Körper passen.");
        }
        else if (Manager.FailedBodies is { Count: > 0 } broken)
        {
            hints.Add($"Nicht alles ließ sich bauen: {string.Join(", ", broken.Take(5))}{(broken.Count > 5 ? $" und {broken.Count - 5} weitere" : "")}");
        }

        return new Tool(
            name, source, purpose, Manager.Body?.Preset ?? "Keine Körperform gewählt", hints.Count > 0, hints, ("Körperform wählen", ChooseBody));
    }

    private Tool AnimationTool()
    {
        var tool = Manager.AnimationTool as PandoraTool;
        var installed = tool is { IsInstalled: true };
        var missing = Manager.MissingAnimationTool is not null;
        var hints = new List<string>();
        if (missing)
        {
            hints.Add("Mindestens eine deiner aktiven Mods bringt eigene Animationen mit und braucht Pandora.");
        }
        else if (Manager.FailedAnimations is { Count: > 0 } failed)
        {
            hints.Add($"Diese Animationen ließen sich nicht bauen: {string.Join(", ", failed)}");
        }

        return new Tool(
            "Pandora", installed ? $"Version {tool!.Version}" : "Animationen",
            "Macht Skyrim neue Animationen bekannt. Es ersetzt FNIS und Nemesis und läuft vor dem Start von selbst, wenn sich etwas geändert hat.",
            installed ? "Bereit" : missing ? "Nicht eingerichtet" : "Nicht nötig", hints.Count > 0, hints,
            installed || tool is null ? null : ("Einrichten", () =>
            {
                new PandoraDialog(tool) { Owner = this }.ShowDialog();
                Try(() => ShowState(null));
            }));
    }

    private Tool OrderTool()
    {
        var order = Manager.Order;
        var problems = order.Notes.Count(note => note.IsError);
        return new Tool(
            "Ladereihenfolge", order.HasRules ? $"Regeln des LOOT-Projekts, Stand {Manager.Rules?.Updated:dd.MM.yyyy}" : "Regeln des LOOT-Projekts",
            "Sortiert die Plugins deiner Mods und kennt viele Unverträglichkeiten. Das ersetzt LOOT und läuft bei jeder Änderung von selbst.",
            order.Plugins.Count == 0 ? "Keine Plugins" : problems > 0 ? (problems == 1 ? "1 Problem" : $"{problems} Probleme") : "Sortiert",
            problems > 0, [],
            order.Plugins.Count == 0 ? null : ("Ansehen", () => Open(new LoadOrderDialog(Manager))));
    }

    private Tool SavesTool()
    {
        var count = Manager.Saves?.List().Count ?? 0;
        return new Tool(
            "Spielstände", "Sicherungen dieses Profils",
            $"Haben sich deine Mods geändert, sichert NordCore vor dem Start die {SaveBackups.MaxSaves} neuesten Spielstände. So kommst du zurück, wenn eine Änderung einen Spielstand beschädigt.",
            count switch { 0 => "Noch keine Sicherung", 1 => "1 Sicherung", _ => $"{count} Sicherungen" }, false, [],
            ("Ansehen", () => Open(new SavesDialog(Manager))));
    }

    private Tool ReportTool()
    {
        var report = Manager.LastReport;
        return new Tool(
            "Letztes Spiel", report is null ? "Spielbericht" : $"{report.Started:dd.MM.yyyy HH:mm} bis {report.Ended:HH:mm}",
            "Zeigt nach dem Spielen, welche Mods SKSE geladen hat. Nach einem Absturz sammelt NordCore Hinweise auf die Ursache.",
            report is null ? "Noch kein Bericht" : report.Crashed ? "Abgestürzt" : report.HasProblems ? "Probleme" : "Alles in Ordnung", report?.HasProblems == true, [],
            report is null ? null : ("Ansehen", () => Open(new ReportDialog(Manager))));
    }

    private void Open(Window dialog)
    {
        dialog.Owner = this;
        dialog.ShowDialog();
        Try(() => ShowState(null));
    }

    private static string StatusOf(ModEntry? entry) => entry is null ? "Nicht eingerichtet" : entry.Enabled ? "Aktiv" : "Aus";

    private static string SourceOf(ModEntry? entry, string otherwise) => entry?.Mod.Version is { } version ? $"Version {version}" : otherwise;

    private void Tool_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ToolList.SelectedIndex < 0)
        {
            return;
        }

        var tool = Selected;
        NameText.Text = tool.Name;
        SourceText.Text = tool.Source;
        PurposeText.Text = tool.Purpose;
        HintText.Text = string.Join("\n", tool.Hints);
        HintText.Visibility = VisibleIf(tool.Hints.Count > 0);
        EnabledPanel.Visibility = VisibleIf(tool.Mod is not null);
        EnabledSwitch.IsChecked = tool.Mod?.Enabled == true;
        EnabledSwitch.Content = tool.Mod?.Enabled == true ? "Ein" : "Aus";
        MainButton.Visibility = VisibleIf(tool.Action is not null);
        MainButton.Content = tool.Action?.Label;
        ReinstallButton.Visibility = RemoveButton.Visibility = VisibleIf(tool.Mod is not null);
    }

    private static Visibility VisibleIf(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void Main_Click(object sender, RoutedEventArgs e) => Selected.Action?.Run();

    private void Enabled_Click(object sender, RoutedEventArgs e)
    {
        if (Selected.Mod is var (mod, enabled))
        {
            Change(mod, () => Manager.SetEnabled(mod, !enabled));
        }
    }

    private void Reinstall_Click(object sender, RoutedEventArgs e) => Reinstall(Selected.Mod!.Mod);

    private void Remove_Click(object sender, RoutedEventArgs e) => Remove(Selected.Mod!.Mod);

    private void AddBody()
    {
        // Schon importiert, nur in diesem Profil noch aus.
        if (Manager.Mods.FirstOrDefault(entry => entry.Mod.IsBodyBase) is { } body)
        {
            Change(body.Mod, () => Manager.SetEnabled(body.Mod, true));
        }
        else
        {
            ImportFrom(DownloadDialog.ForBody());
        }
    }

    private void InstallBodySlide()
    {
        var download = DownloadDialog.ForBodySlide();
        download.Owner = this;
        if (Manager.BodyTool is BodySlideTool tool && download.ShowDialog() == true)
        {
            Change(null, () => tool.Install(download.Archive!), Manager.HasBodies ? ChooseBody : null);
        }
    }

    private void ChooseBody()
    {
        BodyDialog? dialog = null;
        if (Try(() => dialog = new BodyDialog(Manager.ReadBodies(), Manager.Body) { Owner = this }) && dialog!.ShowDialog() == true)
        {
            Change(null, () => Manager.SetBody(dialog.Choice));
        }
    }
}
