using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Die Mods des aktiven Profils. Werkzeuge wie SKSE stehen im eigenen Fenster.</summary>
public partial class ModsDialog : ManagerDialog
{
    private List<ModEntry> _entries = [];
    private List<ModEntry> _shown = [];
    private IReadOnlySet<string> _problems = new HashSet<string>();

    private readonly NexusService _nexus;

    /// <param name="archives">Archive, die gleich nach dem Öffnen importiert werden sollen.</param>
    public ModsDialog(ModManager manager, NexusService nexus, string profileName, IReadOnlyList<string> archives)
        : base(manager)
    {
        InitializeComponent();
        _nexus = nexus;
        nexus.Downloads.Changed += Downloads_Changed;
        Closed += (_, _) => nexus.Downloads.Changed -= Downloads_Changed;
        ShowDownloads();
        ProfileText.Text = profileName;
        ShowState(null);
        ContentRendered += (_, _) =>
        {
            Refresh();
            Import(archives);
        };
    }

    /// <summary>Dateien, die gerade über ein Fenster gezogen werden.</summary>
    public static IReadOnlyList<string> DroppedFiles(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) as string[] ?? [];

    protected override TextBlock ErrorBlock => ErrorText;

    protected override string? SelectedId => ModList.SelectedIndex < 0 ? null : Selected.Mod.Id;

    private ModEntry Selected => _shown[ModList.SelectedIndex];

    protected override void ShowState(string? selectedId)
    {
        var entries = Manager.Mods.Where(entry => !entry.Mod.IsTool).ToList();
        // Eine neu importierte Mod soll man sehen, auch wenn gerade gefiltert wird.
        if (selectedId is not null && _entries.Count > 0 && _entries.All(entry => entry.Mod.Id != selectedId))
        {
            AllFilter.IsChecked = true;
            SearchBox.Text = "";
        }

        _entries = entries;
        _problems = Manager.ModsWithProblems();
        ShowList(selectedId);
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (IsInitialized)
        {
            SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowList(SelectedId);
        }
    }

    private void ShowList(string? selectedId)
    {
        var search = SearchBox.Text.Trim();
        var active = _entries.Count(entry => entry.Enabled);
        CountText.Text = $"{active} von {_entries.Count} aktiv";
        AllFilter.Content = "Alle";
        ActiveFilter.Content = $"Aktiv {active}";
        OffFilter.Content = $"Aus {_entries.Count - active}";
        var updates = _entries.Count(entry => UpdateOf(entry.Mod) is not null);
        UpdateFilter.Content = $"Updates {updates}";
        UpdateFilter.Visibility = updates > 0 || UpdateFilter.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ProblemFilter.Content = $"Probleme {_problems.Count}";
        ProblemFilter.Visibility = _problems.Count > 0 || ProblemFilter.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _shown = _entries.Where(entry =>
            (ActiveFilter.IsChecked != true || entry.Enabled) && (OffFilter.IsChecked != true || !entry.Enabled)
            && (ProblemFilter.IsChecked != true || _problems.Contains(entry.Mod.Id))
            && (UpdateFilter.IsChecked != true || UpdateOf(entry.Mod) is not null)
            && (search.Length == 0 || entry.Mod.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                || entry.Mod.Plugins.Any(plugin => plugin.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)))).ToList();

        // Die Liste entsteht neu, soll aber an derselben Stelle stehen bleiben.
        var scroller = ModList.Template?.FindName("Scroller", ModList) as ScrollViewer;
        var offset = scroller?.VerticalOffset ?? 0;
        ModList.Items.Clear();
        foreach (var entry in _shown)
        {
            ModList.Items.Add(CreateRow(entry));
        }

        NothingText.Visibility = _shown.Count == 0 && _entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Visibility = _entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DetailPanel.Visibility = _shown.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ModList.SelectedIndex = Math.Max(_shown.FindIndex(entry => entry.Mod.Id == selectedId), _shown.Count == 0 ? -1 : 0);
        ModList.UpdateLayout();
        scroller?.ScrollToVerticalOffset(offset);
        ModList.UpdateLayout();
    }

    private ListBoxItem CreateRow(ModEntry entry)
    {
        var (mod, enabled) = entry;
        var toggle = new CheckBox { IsChecked = enabled, Style = (Style)FindResource("RowSwitchStyle"), ToolTip = enabled ? "Ausschalten" : "Einschalten" };
        System.Windows.Automation.AutomationProperties.SetName(toggle, $"{mod.Name} aktiv");
        toggle.Click += (_, _) => SetEnabled(mod, mod, !enabled);
        var row = new DockPanel();
        row.Children.Add(toggle);
        void Mark(string text, string brush)
        {
            var mark = new TextBlock { Text = text, FontSize = 16, Foreground = (Brush)FindResource(brush), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            DockPanel.SetDock(mark, Dock.Right);
            row.Children.Add(mark);
        }

        if (_problems.Contains(mod.Id))
        {
            Mark("Problem", "WarningBrush");
        }

        if (UpdateOf(mod) is not null)
        {
            Mark("Update", "IceBrush");
        }

        row.Children.Add(new TextBlock { Text = mod.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Opacity = enabled ? 1 : 0.5 });
        var item = new ListBoxItem { Content = row };
        System.Windows.Automation.AutomationProperties.SetName(item, $"{mod.Name}, {(enabled ? "aktiv" : "aus")}");
        return item;
    }

    private void Mod_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ModList.SelectedIndex < 0)
        {
            return;
        }

        var (mod, enabled) = Selected;
        NameText.Text = mod.Name;
        SourceText.Text = string.Join("  ·  ", new[]
        {
            mod.Version is null ? "Version unbekannt" : $"Version {mod.Version}",
            mod.Author is null ? null : $"von {mod.Author}",
            FileCount(mod.Files.Count),
            mod.Legacy?.Summary is { } converted ? $"{converted} für die Special Edition umgewandelt" : null,
            mod.Files.Any(ModAnalysis.IsHelper) ? "bringt eigene Programme mit" : null,
            mod.Plugins.Count == 0 ? null : string.Join(", ", mod.Plugins.Select(plugin => plugin.Name)),
        }.Where(text => text is not null));
        IconImage.Source = LoadIcon(Manager.IconOf(mod));
        IconImage.Visibility = IconImage.Source is null ? Visibility.Collapsed : Visibility.Visible;
        SetText(DescriptionText, mod.Package?.Description is { } description ? [description] : []);
        PackageButton.Visibility = SkMod.CannotCreate(mod) is null ? Visibility.Visible : Visibility.Collapsed;
        SettingsButton.Visibility = Manager.SettingsOf(mod).Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EnabledSwitch.IsChecked = enabled;
        EnabledSwitch.Content = enabled ? "Ein" : "Aus";
        SetText(HintText, HintsOf(mod, enabled));
        ShowMissing(mod);
        var update = UpdateOf(mod);
        UpdatePanel.Visibility = update is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateText.Text = update is null ? "" : $"Es gibt eine neuere Fassung: {update.Name}{(update.Version is null ? "" : $", Version {update.Version}")}";
        PageButton.Visibility = _nexus.Downloads.SourceOf(mod) is null ? Visibility.Collapsed : Visibility.Visible;
        SetText(ChoiceText, mod.Choices is { Count: > 0 } choices ? choices.Prepend("Deine Auswahl:") : []);
        SetText(ConflictText, Manager.ConflictsOf(mod).Select(conflict => conflict.Wins
            ? $"Ersetzt {FileCount(conflict.Files)} von „{conflict.Other.Name}“."
            : $"„{conflict.Other.Name}“ ersetzt {FileCount(conflict.Files)} dieser Mod."));
        // Beim Filtern sähe man nicht, woran die Mod vorbeizieht.
        var complete = _shown.Count == _entries.Count;
        UpButton.IsEnabled = complete && ModList.SelectedIndex > 0;
        DownButton.IsEnabled = complete && ModList.SelectedIndex < _entries.Count - 1;
    }

    private IEnumerable<string> HintsOf(Mod mod, bool enabled)
    {
        if (mod.IsEnbPreset && Manager.ActiveEnb is null)
        {
            yield return "Das ist ein Preset für ENB. Es wirkt erst, wenn ENB unter „Werkzeuge“ eingeschaltet ist.";
        }

        foreach (var hint in mod.Hints.Concat(mod.Legacy?.Open ?? []))
        {
            yield return hint;
        }

        if (mod.NeedsSkse && Manager.ActiveSkse is null)
        {
            yield return "Diese Mod braucht SKSE, das in diesem Profil noch nicht aktiv ist. Du findest es unter „Werkzeuge“.";
        }

        if (SkMod.HasScripts(mod.Files) && !Manager.CanRunScripts)
        {
            yield return "Diese Mod hat Skripte für NordCore. In deiner Skyrim-Version kann NordCore sie nicht ausführen, das geht erst ab 1.7.104.";
        }

        if (Manager.MissingPackagesFor(mod.Package).Where(need => !ModAnalysis.IsPlugin(need)).ToList() is { Count: > 0 } missing)
        {
            yield return $"Diese Mod braucht noch: {string.Join(", ", missing)}. Das ist in diesem Profil nicht aktiv.";
        }

        if (Manager.UnfittingPluginsOf(mod) is { Count: > 0 } unfitting)
        {
            yield return Manager.UnfittingHint(unfitting);
        }

        if (enabled && Manager.MissingAddressLibrary.Contains(mod))
        {
            yield return "Diese Mod braucht die Address Library, die in diesem Profil noch nicht aktiv ist. Du findest sie unter „Werkzeuge“.";
        }

        foreach (var note in enabled ? Manager.Order.Notes.Where(note => note.Missing is null && mod.Plugins.Any(plugin => plugin.Name == note.Plugin)) : [])
        {
            yield return mod.Plugins.Count == 1 ? note.Text : $"{note.Plugin}: {note.Text}";
        }

        if (enabled && mod.HasBodyTemplates)
        {
            if (!Manager.HasBodies)
            {
                yield return "Diese Mod baut auf dem Körper CBBE auf, einer eigenen Mod, die hier noch nicht aktiv ist. Unter „Werkzeuge“ hilft dir BodySlide weiter.";
            }
            else if (Manager.Body is not { } body)
            {
                yield return "Wähle unter „Werkzeuge“ bei BodySlide eine Körperform, damit NordCore die Modelle dieser Mod baut. Sonst können sie im Spiel fehlen oder nicht zum Körper passen.";
            }
            else if (Manager.BodyOutdated)
            {
                yield return $"Die Körperform „{body.Preset}“ baut NordCore beim nächsten Start.";
            }
            else if (Manager.FailedBodies is { Count: > 0 } broken)
            {
                yield return $"BodySlide konnte nicht alles bauen: {string.Join(", ", broken.Take(5))}{(broken.Count > 5 ? $" und {broken.Count - 5} weitere" : "")}";
            }
        }

        if (enabled && mod.NeedsPandora)
        {
            if (Manager.MissingAnimationTool is not null)
            {
                yield return "Diese Mod ändert Skyrims Bewegungsabläufe. Dafür braucht NordCore Pandora, siehe „Werkzeuge“.";
            }
            else if (Manager.AnimationsOutdated)
            {
                yield return "Die neuen Bewegungsabläufe baut NordCore beim nächsten Start.";
            }
        }

        // Hinter dem Namen kann in Klammern stehen, welcher Teil fehlt.
        if (enabled && mod.HasAnimations
            && Manager.FailedAnimations.Where(name => mod.Files.Any(file => file.Contains($"/{name.Split(" (")[0]}/", StringComparison.OrdinalIgnoreCase))).ToList() is { Count: > 0 } failed)
        {
            yield return $"Diese Animationen konnte NordCore nicht einbauen: {string.Join(", ", failed)}";
        }
    }

    // Zu allem, was fehlt, gleich der Weg dorthin: einschalten oder herunterladen.
    private void ShowMissing(Mod mod)
    {
        MissingPanel.Children.Clear();
        foreach (var (file, imported) in Manager.MissingFor(mod))
        {
            var button = new Button { Content = imported is null ? "Holen" : "Einschalten", VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(button, $"{file.Name} {button.Content}");
            button.Click += (_, _) =>
            {
                if (imported is null)
                {
                    ImportFrom(DownloadDialog.ForMissing(mod.Name, file));
                }
                else
                {
                    SetEnabled(mod, imported, true);
                }
            };
            DockPanel.SetDock(button, Dock.Right);
            var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            row.Children.Add(button);
            row.Children.Add(new TextBlock
            {
                Text = imported is null ? $"Es fehlt: {file.Name}" : $"„{imported.Name}“ ist importiert, aber aus.",
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 16, 0),
            });
            MissingPanel.Children.Add(row);
        }
    }

    private static string FileCount(int count) => count == 1 ? "1 Datei" : $"{count} Dateien";

    private static void SetText(TextBlock block, IEnumerable<string> lines)
    {
        block.Text = string.Join("\n", lines);
        block.Visibility = block.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Mod-Archiv auswählen",
            Filter = ArchiveFilter,
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) == true)
        {
            Import(dialog.FileNames);
        }
    }

    private void Reinstall_Click(object sender, RoutedEventArgs e) => Reinstall(Selected.Mod);

    private static ImageSource? LoadIcon(string? file)
    {
        if (file is null)
        {
            return null;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            // Sofort laden, sonst bleibt die Datei gesperrt und die Mod ließe sich nicht entfernen.
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.DecodePixelWidth = 168;
            image.UriSource = new Uri(Path.GetFullPath(file));
            image.EndInit();
            return image;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FormatException or ArgumentException or OverflowException)
        {
            Log.Write($"Bild der Mod nicht lesbar: {file}: {e.Message}");
            return null;
        }
    }

    private void Package_Click(object sender, RoutedEventArgs e)
    {
        var mod = Selected.Mod;
        var dialog = new SaveFileDialog
        {
            Title = "Als .skmod speichern",
            Filter = "NordCore-Mod (*.skmod)|*.skmod",
            FileName = string.Concat(mod.Name.Split(Path.GetInvalidFileNameChars())) + SkMod.Extension,
        };
        if (dialog.ShowDialog(this) == true)
        {
            Change(mod, () => Manager.CreatePackage(mod, dialog.FileName), () => ErrorText.Text = mod.Package is null
                ? "Gespeichert. Fremde Mods darfst du nur mit Erlaubnis ihres Autors weitergeben." : "Gespeichert.");
        }
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var mod = Selected.Mod;
        Try(() =>
        {
            var dialog = new SettingsDialog(mod.Name, Manager.SettingsOf(mod), Manager.SettingValuesOf(mod)) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                Change(mod, () => Manager.SetSettings(mod, dialog.Values), () => ErrorText.Text = $"Gespeichert. Die Einstellungen von „{mod.Name}“ gelten ab dem nächsten Start.");
            }
        });
    }

    private void Remove_Click(object sender, RoutedEventArgs e) => Remove(Selected.Mod);

    private void Tools_Click(object sender, RoutedEventArgs e) => OpenOther(new ToolsDialog(Manager, ProfileText.Text));

    private NexusUpdate? UpdateOf(Mod mod) => _nexus.Updates.For(mod);

    private void Downloads_Changed() => Dispatcher.BeginInvoke(ShowDownloads);

    private void ShowDownloads() => DownloadsButton.Content = DownloadsDialog.ButtonText(_nexus.Downloads);

    private void Downloads_Click(object sender, RoutedEventArgs e) => OpenOther(new DownloadsDialog(Manager, _nexus));

    private void Lists_Click(object sender, RoutedEventArgs e)
    {
        OpenOther(new ModListDialog(Manager, _nexus));
        ProfileText.Text = $"Profil: {Manager.ProfileName}";
    }

    private void OpenOther(Window dialog)
    {
        var selected = SelectedId;
        dialog.Owner = this;
        dialog.ShowDialog();
        Try(() => ShowState(selected));
    }

    private void Page_Click(object sender, RoutedEventArgs e)
    {
        if (_nexus.Downloads.SourceOf(Selected.Mod) is { } source)
        {
            ErrorText.Text = WebPage.Open(NexusLink.PageOf(source.ModId)) ?? "";
        }
    }

    private async void Updates_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        UpdatesButton.IsEnabled = false;
        var progress = new Progress<double>(value => UpdatesButton.Content = $"Suche … {value:P0}");
        try
        {
            var (found, unknown) = await _nexus.Updates.Check(Manager.Mods.Select(entry => entry.Mod).ToList(), progress);
            ErrorText.Text = (found switch { 0 => "Keine Updates gefunden.", 1 => "1 Update gefunden.", _ => $"{found} Updates gefunden." })
                + (unknown == 0 ? "" : $" Bei {unknown} {(unknown == 1 ? "Mod" : "Mods")} ließ sich das nicht prüfen, weil die Herkunft unbekannt ist.");
            ShowList(SelectedId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Updates nicht gesucht: {ex.Message}");
            ErrorText.Text = ex.Message;
        }
        finally
        {
            UpdatesButton.Content = "Updates suchen";
            UpdatesButton.IsEnabled = true;
        }
    }

    private async void GetUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (UpdateOf(Selected.Mod) is { } update)
        {
            GetUpdateButton.IsEnabled = false;
            ErrorText.Text = await NexusFetch.Start(_nexus, update.ModId, update.FileId);
            GetUpdateButton.IsEnabled = true;
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedFiles(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    // Erst den Drop beenden, sonst bleibt der Explorer blockiert, solange die Vorschau offen ist.
    private void Window_Drop(object sender, DragEventArgs e)
    {
        var files = DroppedFiles(e);
        Dispatcher.BeginInvoke(() => Import(files));
    }

    private void Enabled_Click(object sender, RoutedEventArgs e)
    {
        var (mod, enabled) = Selected;
        SetEnabled(mod, mod, !enabled);
    }

    private void Up_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);

    private void Down_Click(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int step)
    {
        var mod = Selected.Mod;
        Change(mod, () => Manager.Move(mod, step));
    }

}
