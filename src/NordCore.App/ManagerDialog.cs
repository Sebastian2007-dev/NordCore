using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Gemeinsames der Fenster „Mods“ und „Werkzeuge“: importieren, ändern und Fehler melden.</summary>
public abstract class ManagerDialog(ModManager manager) : Window
{
    protected const string ArchiveFilter = "Mod-Archive (*.zip;*.7z;*.rar)|*.zip;*.7z;*.rar";

    private bool _busy;

    protected ModManager Manager { get; } = manager;

    protected abstract TextBlock ErrorBlock { get; }

    /// <summary>Zeigt den aktuellen Stand und wählt nach Möglichkeit diese Mod aus.</summary>
    protected abstract void ShowState(string? selectedId);

    // Plugins und Regeln können sich seit dem letzten Mal geändert haben, die Hinweise sollen dazu passen.
    protected void Refresh(Action? next = null)
    {
        if (GameLauncher.IsGameRunning() || Manager.Mods.All(entry => !entry.Enabled))
        {
            next?.Invoke();
            return;
        }

        Change(null, () =>
        {
            Manager.Rules?.Refresh(TimeSpan.FromSeconds(8)).Wait();
            try
            {
                Manager.Sync();
            }
            catch (Exception e) when (IsExpected(e))
            {
                // Den Grund nennt schon das Hauptfenster, hier soll man ihn beheben können.
                Log.Write($"Abgleich beim Öffnen übersprungen: {e.Message}");
            }
        }, next);
    }

    protected void Import(IReadOnlyList<string> archives)
    {
        ErrorBlock.Text = "";
        foreach (var archive in archives)
        {
            var dialog = new ImportDialog(Manager, archive) { Owner = this };
            dialog.ShowDialog();
            if (dialog.Imported is not { } mod)
            {
                continue;
            }

            ShowState(mod.Id);
            void ShowPlace()
            {
                if (mod.IsTool != this is ToolsDialog)
                {
                    ErrorBlock.Text = $"„{mod.Name}“ findest du unter „{(mod.IsTool ? "Werkzeuge" : "Mods")}“.";
                }
            }

            if (dialog.EnableAfterImport)
            {
                Change(mod, () => Manager.SetEnabled(mod, true), ShowPlace);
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

    protected void Reinstall(Mod mod)
    {
        ErrorBlock.Text = "";
        if (GameLauncher.IsGameRunning())
        {
            ErrorBlock.Text = "Skyrim läuft gerade. Beende das Spiel, bevor du Mods änderst.";
            return;
        }

        var archive = new[] { mod.ArchivePath, Path.Combine(Skse.DownloadFolder, mod.ArchiveName) }.FirstOrDefault(File.Exists)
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

    // Bei großen Mods dauert das Einsetzen, die Oberfläche soll dabei nicht einfrieren.
    protected async void Change(Mod? selected, Action action, Action? next = null)
    {
        ErrorBlock.Text = "";
        if (GameLauncher.IsGameRunning())
        {
            ErrorBlock.Text = "Skyrim läuft gerade. Beende das Spiel, bevor du Mods änderst.";
            ShowState(selected?.Id);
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
