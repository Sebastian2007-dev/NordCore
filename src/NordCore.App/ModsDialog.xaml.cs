using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Die Mods des aktiven Profils. Werkzeuge wie SKSE stehen im eigenen Fenster.</summary>
public partial class ModsDialog : ManagerDialog
{
    private IReadOnlyList<ModEntry> _entries = [];

    /// <param name="archives">Archive, die gleich nach dem Öffnen importiert werden sollen.</param>
    public ModsDialog(ModManager manager, string profileName, IReadOnlyList<string> archives)
        : base(manager)
    {
        InitializeComponent();
        ProfileText.Text = profileName;
        ShowState(null);
        ContentRendered += (_, _) => Refresh(() => Import(archives));
    }

    /// <summary>Dateien, die gerade über ein Fenster gezogen werden.</summary>
    public static IReadOnlyList<string> DroppedFiles(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) as string[] ?? [];

    protected override TextBlock ErrorBlock => ErrorText;

    private ModEntry Selected => _entries[ModList.SelectedIndex];

    protected override void ShowState(string? selectedId)
    {
        _entries = Manager.Mods.Where(entry => !entry.Mod.IsTool).ToList();
        ModList.Items.Clear();
        foreach (var (mod, enabled) in _entries)
        {
            var item = new StackPanel();
            item.Children.Add(new TextBlock { Text = mod.Name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 290 });
            item.Children.Add(new TextBlock
            {
                Text = enabled ? "Aktiv" : "Aus",
                FontSize = 16,
                Foreground = (Brush)FindResource(enabled ? "IceBrush" : "MutedBrush"),
            });
            ModList.Items.Add(new ListBoxItem { Content = item });
            System.Windows.Automation.AutomationProperties.SetName((ListBoxItem)ModList.Items[^1]!, mod.Name);
        }

        EmptyText.Visibility = _entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DetailPanel.Visibility = _entries.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ModList.SelectedIndex = Math.Max(_entries.ToList().FindIndex(entry => entry.Mod.Id == selectedId), _entries.Count == 0 ? -1 : 0);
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
            mod.Plugins.Count == 0 ? null : string.Join(", ", mod.Plugins.Select(plugin => plugin.Name)),
        }.Where(text => text is not null));
        EnabledSwitch.IsChecked = enabled;
        EnabledSwitch.Content = enabled ? "Ein" : "Aus";
        SetText(HintText, HintsOf(mod, enabled));
        ShowMissing(mod);
        SetText(ChoiceText, mod.Choices is { Count: > 0 } choices ? choices.Prepend("Deine Auswahl:") : []);
        SetText(ConflictText, Manager.ConflictsOf(mod).Select(conflict => conflict.Wins
            ? $"Ersetzt {FileCount(conflict.Files)} von „{conflict.Other.Name}“."
            : $"„{conflict.Other.Name}“ ersetzt {FileCount(conflict.Files)} dieser Mod."));
        UpButton.IsEnabled = ModList.SelectedIndex > 0;
        DownButton.IsEnabled = ModList.SelectedIndex < _entries.Count - 1;
    }

    private IEnumerable<string> HintsOf(Mod mod, bool enabled)
    {
        if (mod.IsEnbPreset && Manager.ActiveEnb is null)
        {
            yield return "Das ist ein Preset für ENB. Es wirkt erst, wenn ENB unter „Werkzeuge“ eingeschaltet ist.";
        }

        foreach (var hint in mod.Hints)
        {
            yield return hint;
        }

        if (mod.NeedsSkse && Manager.ActiveSkse is null)
        {
            yield return "Diese Mod braucht SKSE, das in diesem Profil noch nicht aktiv ist. Du findest es unter „Werkzeuge“.";
        }

        if (Manager.UnfittingPluginsOf(mod) is { Count: > 0 } unfitting)
        {
            yield return $"SKSE lädt {string.Join(", ", unfitting)} nicht, weil diese Ausgabe der Mod nicht für Skyrim {Manager.GameVersion!.ToString(3)} gemacht ist. Suche auf der Seite der Mod nach einer passenden.";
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

        if (!enabled || !mod.HasAnimations)
        {
            yield break;
        }

        if (Manager.MissingAnimationTool is not null)
        {
            yield return "Diese Mod bringt eigene Animationen mit. Dafür braucht NordCore Pandora, siehe „Werkzeuge“.";
        }
        else if (Manager.AnimationsOutdated)
        {
            yield return "Die Animationen baut NordCore beim nächsten Start.";
        }
        else if (Manager.FailedAnimations.Where(name => mod.Files.Any(file => file.Contains($"/{name}/", StringComparison.OrdinalIgnoreCase))).ToList()
            is { Count: > 0 } failed)
        {
            yield return $"Diese Animationen ließen sich nicht bauen: {string.Join(", ", failed)}";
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
                    Change(mod, () => Manager.SetEnabled(imported, true));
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

    private void Remove_Click(object sender, RoutedEventArgs e) => Remove(Selected.Mod);

    private void Tools_Click(object sender, RoutedEventArgs e)
    {
        var selected = ModList.SelectedIndex < 0 ? null : Selected.Mod.Id;
        new ToolsDialog(Manager, ProfileText.Text) { Owner = this }.ShowDialog();
        Try(() => ShowState(selected));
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
        Change(mod, () => Manager.SetEnabled(mod, !enabled));
    }

    private void Up_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);

    private void Down_Click(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int step)
    {
        var mod = Selected.Mod;
        Change(mod, () => Manager.Move(mod, step));
    }

}
