using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using NordCore.Core;

namespace NordCore.App;

public partial class ModsDialog : Window
{
    private const string ArchiveFilter = "Mod-Archive (*.zip;*.7z;*.rar)|*.zip;*.7z;*.rar";

    private readonly ModManager _manager;
    private IReadOnlyList<ModEntry> _entries = [];
    private bool _busy;

    /// <param name="archives">Archive, die gleich nach dem Öffnen importiert werden sollen.</param>
    public ModsDialog(ModManager manager, string profileName, IReadOnlyList<string> archives)
    {
        InitializeComponent();
        _manager = manager;
        ProfileText.Text = $"Profil: {profileName}";
        ShowMods(null);
        ContentRendered += (_, _) => Refresh(archives);
    }

    /// <summary>Dateien, die gerade über ein Fenster gezogen werden.</summary>
    public static IReadOnlyList<string> DroppedFiles(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) as string[] ?? [];

    // Plugins und Regeln können sich seit dem letzten Mal geändert haben, die Hinweise sollen dazu passen.
    private void Refresh(IReadOnlyList<string> archives)
    {
        if (GameLauncher.IsGameRunning() || _entries.All(entry => !entry.Enabled))
        {
            Import(archives);
            return;
        }

        Change(_entries[0].Mod, () =>
        {
            _manager.Rules?.Refresh(TimeSpan.FromSeconds(8)).Wait();
            try
            {
                _manager.Sync();
            }
            catch (Exception e) when (IsExpected(e))
            {
                // Den Grund nennt schon das Hauptfenster, hier soll man ihn beheben können.
                Log.Write($"Abgleich beim Öffnen übersprungen: {e.Message}");
            }
        }, () => Import(archives));
    }

    private ModEntry Selected => _entries[ModList.SelectedIndex];

    private void ShowMods(string? selectedId)
    {
        _entries = _manager.Mods;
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

        SkseButton.Visibility = _manager.ActiveSkse is null ? Visibility.Visible : Visibility.Collapsed;
        PandoraButton.Visibility = _manager.MissingAnimationTool is null ? Visibility.Collapsed : Visibility.Visible;
        BodyButton.Visibility = _manager.HasBodies || _manager.NeedsBodies ? Visibility.Visible : Visibility.Collapsed;
        EnbButton.Visibility = _entries.Any(entry => entry.Mod.IsEnb) ? Visibility.Collapsed : Visibility.Visible;
        OrderButton.Visibility = _manager.Order.Plugins.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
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
        SetText(HintText, mod.IsSkse ? [] : HintsOf(mod, enabled));
        SetText(ChoiceText, mod.Choices is { Count: > 0 } choices ? choices.Prepend("Deine Auswahl:") : []);
        SetText(ConflictText, _manager.ConflictsOf(mod).Select(conflict => conflict.Wins
            ? $"Ersetzt {FileCount(conflict.Files)} von „{conflict.Other.Name}“."
            : $"„{conflict.Other.Name}“ ersetzt {FileCount(conflict.Files)} dieser Mod."));
        UpButton.IsEnabled = ModList.SelectedIndex > 0;
        DownButton.IsEnabled = ModList.SelectedIndex < _entries.Count - 1;
    }

    private IEnumerable<string> HintsOf(Mod mod, bool enabled)
    {
        if (mod.IsEnb)
        {
            if (enabled && !_manager.HasEnbPreset)
            {
                yield return "ENB allein sieht unfertig aus. Importiere dazu ein ENB-Preset als weitere Mod, zum Beispiel von Nexus.";
            }

            if (enabled && _manager.EnbNeedsRenderTargets)
            {
                yield return "Schalte in den Grafikoptionen unter „Effekte“ die „64-Bit-Renderziele“ ein, sonst stimmen die Farben nicht.";
            }

            yield break;
        }

        if (mod.IsEnbPreset && _manager.ActiveEnb is null)
        {
            yield return "Das ist ein Preset für ENB. Es wirkt erst, wenn ENB in diesem Profil aktiv ist.";
        }

        foreach (var hint in mod.Hints)
        {
            yield return hint;
        }

        if (mod.NeedsSkse && _manager.ActiveSkse is null)
        {
            yield return "Diese Mod braucht SKSE, das in diesem Profil noch nicht aktiv ist.";
        }

        foreach (var note in enabled ? _manager.Order.Notes.Where(note => mod.Plugins.Any(plugin => plugin.Name == note.Plugin)) : [])
        {
            yield return mod.Plugins.Count == 1 ? note.Text : $"{note.Plugin}: {note.Text}";
        }

        if (enabled && mod.HasBodyTemplates)
        {
            if (!_manager.HasBodies)
            {
                yield return "Diese Mod baut auf dem Körper CBBE auf, einer eigenen Mod, die hier noch nicht aktiv ist. Klicke links auf „Körperform“, um sie einzurichten.";
            }
            else if (_manager.Body is not { } body)
            {
                yield return "Wähle links eine „Körperform“, damit NordCore die Modelle dieser Mod baut. Sonst können sie im Spiel fehlen oder nicht zum Körper passen.";
            }
            else if (_manager.BodyOutdated)
            {
                yield return $"Die Körperform „{body.Preset}“ baut NordCore beim nächsten Start.";
            }
            else if (_manager.FailedBodies is { Count: > 0 } broken)
            {
                yield return $"BodySlide konnte nicht alles bauen: {string.Join(", ", broken.Take(5))}{(broken.Count > 5 ? $" und {broken.Count - 5} weitere" : "")}";
            }
        }

        if (!enabled || !mod.HasAnimations)
        {
            yield break;
        }

        if (_manager.MissingAnimationTool is not null)
        {
            yield return "Diese Mod bringt eigene Animationen mit. Dafür braucht NordCore Pandora.";
        }
        else if (_manager.AnimationsOutdated)
        {
            yield return "Die Animationen baut NordCore beim nächsten Start.";
        }
        else if (_manager.FailedAnimations.Where(name => mod.Files.Any(file => file.Contains($"/{name}/", StringComparison.OrdinalIgnoreCase))).ToList()
            is { Count: > 0 } failed)
        {
            yield return $"Diese Animationen ließen sich nicht bauen: {string.Join(", ", failed)}";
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

    private void Skse_Click(object sender, RoutedEventArgs e)
    {
        if (_manager.FittingSkse is { } skse)
        {
            Change(skse, () => _manager.SetEnabled(skse, true));
            return;
        }

        ImportFrom(DownloadDialog.ForSkse(_manager.GameVersion));
    }

    private void Pandora_Click(object sender, RoutedEventArgs e)
    {
        if (_manager.MissingAnimationTool is PandoraTool tool)
        {
            new PandoraDialog(tool) { Owner = this }.ShowDialog();
            Try(() => ShowMods(Selected.Mod.Id));
        }
    }

    private void Order_Click(object sender, RoutedEventArgs e) => new LoadOrderDialog(
        _manager.Order, _entries.Where(entry => entry.Enabled).Select(entry => entry.Mod).ToList(), _manager.Rules?.Updated) { Owner = this }.ShowDialog();

    private void Enb_Click(object sender, RoutedEventArgs e) => ImportFrom(DownloadDialog.ForEnb());

    private void ImportFrom(DownloadDialog dialog)
    {
        dialog.Owner = this;
        if (dialog.ShowDialog() == true)
        {
            Import([dialog.Archive!]);
        }
    }

    private void Body_Click(object sender, RoutedEventArgs e)
    {
        var mod = Selected.Mod;
        if (!_manager.HasBodies)
        {
            // Schon importiert, nur in diesem Profil noch aus.
            if (_entries.FirstOrDefault(entry => entry.Mod.IsBodyBase) is { } body)
            {
                Change(body.Mod, () => _manager.SetEnabled(body.Mod, true));
            }
            else
            {
                ImportFrom(DownloadDialog.ForBody());
            }

            return;
        }

        if (_manager.BodyTool is BodySlideTool { IsInstalled: false } tool)
        {
            var download = DownloadDialog.ForBodySlide();
            download.Owner = this;
            if (download.ShowDialog() == true)
            {
                Change(mod, () => tool.Install(download.Archive!), ChooseBody);
            }

            return;
        }

        ChooseBody();
    }

    private void ChooseBody()
    {
        var mod = Selected.Mod;
        BodyDialog? dialog = null;
        if (Try(() => dialog = new BodyDialog(_manager.ReadBodies(), _manager.Body) { Owner = this }) && dialog!.ShowDialog() == true)
        {
            Change(mod, () => _manager.SetBody(dialog.Choice));
        }
    }

    private void Reinstall_Click(object sender, RoutedEventArgs e)
    {
        var mod = Selected.Mod;
        ErrorText.Text = "";
        if (GameLauncher.IsGameRunning())
        {
            ErrorText.Text = "Skyrim läuft gerade. Beende das Spiel, bevor du Mods änderst.";
            return;
        }

        var archive = new[] { mod.ArchivePath, Path.Combine(Skse.DownloadFolder, mod.ArchiveName) }.FirstOrDefault(File.Exists)
            ?? ChooseArchive($"Archiv von „{mod.Name}“ auswählen");
        while (archive is not null)
        {
            var dialog = new ImportDialog(_manager, archive, mod) { Owner = this };
            dialog.ShowDialog();
            archive = dialog.WantsOtherArchive ? ChooseArchive($"Archiv für „{mod.Name}“ auswählen") : null;
        }

        Try(() => ShowMods(mod.Id));
    }

    private string? ChooseArchive(string title)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = ArchiveFilter };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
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

    private void Import(IReadOnlyList<string> archives)
    {
        ErrorText.Text = "";
        foreach (var archive in archives)
        {
            var dialog = new ImportDialog(_manager, archive) { Owner = this };
            dialog.ShowDialog();
            if (dialog.Imported is not { } mod)
            {
                continue;
            }

            ShowMods(mod.Id);
            if (dialog.EnableAfterImport)
            {
                Change(mod, () => _manager.SetEnabled(mod, true));
            }
        }
    }

    private void Enabled_Click(object sender, RoutedEventArgs e)
    {
        var (mod, enabled) = Selected;
        Change(mod, () => _manager.SetEnabled(mod, !enabled));
    }

    private void Up_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);

    private void Down_Click(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int step)
    {
        var mod = Selected.Mod;
        Change(mod, () => _manager.Move(mod, step));
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        var mod = Selected.Mod;
        IReadOnlyList<string> others = [];
        if (!Try(() => others = _manager.OtherProfilesUsing(mod)))
        {
            return;
        }

        var dialog = new ConfirmDialog(
            "Mod entfernen",
            $"„{mod.Name}“ aus NordCore und aus dem Spiel entfernen?",
            (others.Count == 0 ? "" : $"Sie ist auch in diesen Profilen aktiv: {string.Join(", ", others)}. ")
                + "Das ursprüngliche Archiv und deine Spielstände bleiben erhalten.",
            "Entfernen") { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            Change(null, () => _manager.Remove(mod));
        }
    }

    // Bei großen Mods dauert das Einsetzen, die Oberfläche soll dabei nicht einfrieren.
    private async void Change(Mod? selected, Action action, Action? next = null)
    {
        ErrorText.Text = "";
        if (GameLauncher.IsGameRunning())
        {
            ErrorText.Text = "Skyrim läuft gerade. Beende das Spiel, bevor du Mods änderst.";
            ShowMods(selected?.Id);
            return;
        }

        IsEnabled = false;
        _busy = true;
        Mouse.OverrideCursor = Cursors.Wait;
        Exception? error = null;
        try
        {
            await Task.Run(action);
        }
        catch (Exception e) when (IsExpected(e))
        {
            error = e;
        }
        finally
        {
            Mouse.OverrideCursor = null;
            _busy = false;
            IsEnabled = true;
        }

        Try(() => ShowMods(selected?.Id));
        if (error is not null)
        {
            Report(error);
        }
        else
        {
            next?.Invoke();
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        e.Cancel = _busy;
        base.OnClosing(e);
    }

    private bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception e) when (IsExpected(e))
        {
            Report(e);
            return false;
        }
    }

    private void Report(Exception e)
    {
        Log.Write($"Mod-Änderung fehlgeschlagen: {e}");
        ErrorText.Text = e.Message;
    }

    private static bool IsExpected(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException;
}
