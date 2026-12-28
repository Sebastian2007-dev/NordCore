using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Gemeinsames der Fenster „Mods“ und „Werkzeuge“: importieren, ändern und Fehler melden.</summary>
public abstract class ManagerDialog(ModManager manager) : Window
{
    protected const string ArchiveFilter = "Mods (*.skmod;*.zip;*.7z;*.rar)|*.skmod;*.zip;*.7z;*.rar";

    private bool _busy;

    protected ModManager Manager { get; } = manager;

    protected abstract TextBlock ErrorBlock { get; }

    /// <summary>Zeigt den aktuellen Stand und wählt nach Möglichkeit diese Mod aus.</summary>
    protected abstract void ShowState(string? selectedId);

    /// <summary>Die gerade gewählte Mod, damit sie beim Auffrischen gewählt bleibt.</summary>
    protected virtual string? SelectedId => null;

    // Plugins und Regeln können sich seit dem letzten Mal geändert haben. Das läuft nebenher, am Spiel ändert es nichts.
    protected async void Refresh()
    {
        if (Manager.Mods.All(entry => !entry.Enabled))
        {
            return;
        }

        try
        {
            await Task.Run(async () =>
            {
                Manager.RefreshOrder();
                await Dispatcher.InvokeAsync(ShowCurrent);
                if (Manager.Rules is { IsOutdated: true } rules)
                {
                    await rules.Refresh(TimeSpan.FromSeconds(20));
                    Manager.RefreshOrder();
                    await Dispatcher.InvokeAsync(ShowCurrent);
                }
            });
        }
        catch (Exception e) when (IsExpected(e))
        {
            Log.Write($"Hinweise nicht aufgefrischt: {e.Message}");
        }
    }

    private void ShowCurrent()
    {
        if (IsVisible && !_busy)
        {
            ShowState(SelectedId);
        }
    }

    /// <param name="choices">Vorgabe für den Auswahl-Installer.</param>
    protected void Import(IReadOnlyList<string> archives, IReadOnlyList<string>? choices = null)
    {
        ErrorBlock.Text = "";
        foreach (var archive in archives)
        {
            var dialog = new ImportDialog(Manager, archive, choices: choices) { Owner = this };
            dialog.ShowDialog();
            if (dialog.Imported is not { } mod)
            {
                continue;
            }

            ShowState(mod.Id);
            void ShowPlace()
            {
                if (this is ModsDialog or ToolsDialog && mod.IsTool != this is ToolsDialog)
                {
                    ErrorBlock.Text = $"„{mod.Name}“ findest du unter „{(mod.IsTool ? "Werkzeuge" : "Mods")}“.";
                }
            }

            if (dialog.EnableAfterImport)
            {
                SetEnabled(mod, mod, true, ShowPlace);
            }
            else
            {
                ShowPlace();
            }
        }
    }

    protected void ImportFrom(DownloadDialog dialog)
    {
        dialog.Owner = this;
        if (dialog.ShowDialog() == true)
        {
            Import([dialog.Archive!]);
        }
    }

    /// <param name="archive">Eine neuere Fassung statt des bisherigen Archivs.</param>
    protected void Reinstall(Mod mod, string? archive = null)
    {
        ErrorBlock.Text = "";
        if (GameLauncher.IsGameRunning())
        {
            ErrorBlock.Text = "Skyrim läuft gerade. Beende das Spiel, bevor du Mods änderst.";
            return;
        }

        archive ??= new[] { mod.ArchivePath, Path.Combine(Skse.DownloadFolder, mod.ArchiveName) }.FirstOrDefault(File.Exists)
            ?? ChooseArchive($"Archiv von „{mod.Name}“ auswählen");
        while (archive is not null)
        {
            var dialog = new ImportDialog(Manager, archive, mod) { Owner = this };
            dialog.ShowDialog();
            archive = dialog.WantsOtherArchive ? ChooseArchive($"Archiv für „{mod.Name}“ auswählen") : null;
        }

        Try(() => ShowState(mod.Id));
    }

    private string? ChooseArchive(string title)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = ArchiveFilter };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    protected void Remove(Mod mod)
    {
        IReadOnlyList<string> others = [];
        if (!Try(() => others = Manager.OtherProfilesUsing(mod)))
        {
            return;
        }

        var dialog = new ConfirmDialog(
            mod.IsTool ? "Werkzeug entfernen" : "Mod entfernen",
            $"„{mod.Name}“ aus NordCore und aus dem Spiel entfernen?",
            (others.Count == 0 ? "" : $"Sie ist auch in diesen Profilen aktiv: {string.Join(", ", others)}. ")
                + "Das ursprüngliche Archiv und deine Spielstände bleiben erhalten.",
            "Entfernen") { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            Change(null, () => Manager.Remove(mod));
        }
    }

    /// <summary>Schaltet eine Mod um und nennt, was dafür mit eingeschaltet wurde.</summary>
    protected void SetEnabled(Mod selected, Mod mod, bool enabled, Action? next = null)
    {
        IReadOnlyList<Mod> needed = [];
        Change(selected, () => needed = Manager.SetEnabled(mod, enabled), () =>
        {
            next?.Invoke();
            if (needed.Count > 0)
            {
                var names = string.Join(", ", needed.Select(other => $"„{other.Name}“"));
                ErrorBlock.Text = $"{names} {(needed.Count == 1 ? "ist" : "sind")} jetzt auch an, denn „{mod.Name}“ braucht das. {ErrorBlock.Text}".TrimEnd();
            }
        });
    }

    // Bei großen Mods dauert das Einsetzen, die Oberfläche soll dabei nicht einfrieren.
    protected async void Change(Mod? selected, Action action, Action? next = null)
    {
        if (_busy)
        {
            return;
        }

        ErrorBlock.Text = "";
        if (GameLauncher.IsGameRunning())
        {
            ErrorBlock.Text = "Skyrim läuft gerade. Beende das Spiel, bevor du Mods änderst.";
            ShowState(selected?.Id);
            return;
        }

        _busy = true;
        IsHitTestVisible = false;
        Mouse.OverrideCursor = Cursors.Wait;
        Exception? error = null;
        // Erst nach einer Sekunde, damit bei kleinen Mods nichts aufblitzt.
        var start = DateTime.UtcNow;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            if (DateTime.UtcNow - start is { TotalSeconds: >= 1 } time)
            {
                ErrorBlock.Text = (Manager.DeployProgress is { } progress
                    ? $"Dateien im Spiel werden angepasst: {ImportWatch.CountOf(progress.Done, progress.Total)}"
                    : "Änderung wird übernommen …") + $"  ·  läuft seit {ImportWatch.Clock(time)}";
            }
        };
        timer.Start();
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
            timer.Stop();
            ErrorBlock.Text = "";
            Mouse.OverrideCursor = null;
            _busy = false;
            IsHitTestVisible = true;
        }

        Try(() => ShowState(selected?.Id));
        if (error is not null)
        {
            Report(error);
        }
        else
        {
            next?.Invoke();
        }
    }

    // Gesperrt ohne IsEnabled, denn sonst blitzt bei jeder Änderung das ganze Fenster grau auf.
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        e.Handled = _busy;
        base.OnPreviewKeyDown(e);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        e.Cancel = _busy;
        base.OnClosing(e);
    }

    protected bool Try(Action action)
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
        ErrorBlock.Text = e.Message;
    }

    private static bool IsExpected(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException;
}
