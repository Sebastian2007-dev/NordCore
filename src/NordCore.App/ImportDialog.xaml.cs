using System.ComponentModel;
using System.IO;
using System.Windows;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Zeigt, was in einem Archiv steckt, und importiert es auf Wunsch.</summary>
public partial class ImportDialog : Window
{
    private const int ShownFiles = 6;

    private readonly ModManager _manager;
    private readonly string _file;
    private readonly CancellationTokenSource _cancel = new();
    private ModArchive? _archive;
    private ModAnalysis? _analysis;
    private UnpackedMod? _unpacked;
    private bool _busy;

    public ImportDialog(ModManager manager, string file)
    {
        InitializeComponent();
        _manager = manager;
        _file = file;
        NameText.Text = Path.GetFileName(file);
        ShowText("Archiv wird gelesen …", "", "");
        ShowButtons(false);
        Progress.IsIndeterminate = true;
        Loaded += async (_, _) => await Analyze();
    }

    public Mod? Imported { get; private set; }

    public bool EnableAfterImport { get; private set; }

    private Task Analyze() => Run(async () =>
    {
        (_archive, _analysis) = await Task.Run(() =>
        {
            var archive = ModArchive.Open(_file);
            try
            {
                return (archive, ModAnalysis.Of(archive));
            }
            catch
            {
                archive.Dispose();
                throw;
            }
        });
        ShowAnalysis(_analysis);
    });

    private void ShowAnalysis(ModAnalysis analysis)
    {
        NameText.Text = analysis.Name;
        SourceText.Text = (analysis.Version is null ? "Version unbekannt" : $"Version {analysis.Version}")
            + (analysis.Author is null ? "" : $"  ·  von {analysis.Author}");
        if (analysis.Problem is { } problem)
        {
            Log.Write($"Import abgelehnt: {Path.GetFileName(_file)}: {problem}");
            ShowText("", problem, "");
            return;
        }

        if (analysis.HasInstaller)
        {
            var unpacked = _archive!.Files.Sum(file => file.Size) / 1024 / 1024;
            ShowText(
                $"Bei dieser Mod kannst du auswählen, was installiert wird. NordCore entpackt sie zuerst ({unpacked} MB), danach folgen die Fragen."
                    + (unpacked > 500 ? "\nBei dieser Größe dauert das einen Moment." : ""),
                "", "");
            ShowButtons(true);
            return;
        }

        var size = analysis.Files.Sum(file => file.Size) / 1024.0 / 1024.0;
        var folders = analysis.Files.Where(file => file.Target.Contains('/') && !file.Target.StartsWith('@')).Select(file => file.Target.Split('/')[0].ToLowerInvariant())
            .Distinct().Order().ToList();
        var plugins = analysis.Plugins.ToList();
        ShowText(
            $"{analysis.Files.Count} {(analysis.Files.Count == 1 ? "Datei" : "Dateien")}, {(size < 0.1 ? "unter 0,1" : size.ToString("0.#"))} MB"
                + (plugins.Count == 0 ? "" : $"\nPlugins: {string.Join(", ", plugins)}")
                + (folders.Count == 0 ? "" : $"\nOrdner: {string.Join(", ", folders)}"),
            string.Join("\n", analysis.NeedsSkse ? analysis.Hints.Append("Diese Mod braucht SKSE. Du kannst es im Fenster „Mods“ einrichten.") : analysis.Hints),
            analysis.Skipped.Count == 0 ? "" : $"Wird nicht übernommen ({analysis.Skipped.Count}):\n"
                + string.Join("\n", analysis.Skipped.Take(ShownFiles))
                + (analysis.Skipped.Count > ShownFiles ? "\n…" : ""));
        ShowButtons(true);
    }

    private void Enable_Click(object sender, RoutedEventArgs e) => StartImport(true);

    private void Import_Click(object sender, RoutedEventArgs e) => StartImport(false);

    private async void StartImport(bool enable)
    {
        ShowButtons(false);
        Progress.Visibility = Visibility.Visible;
        var progress = new Progress<double>(value => Progress.Value = value);
        await Run(async () =>
        {
            Imported = _analysis!.HasInstaller
                ? await ImportWithChoices(progress)
                : await Task.Run(() => _manager.Import(_archive!, _analysis, progress, _cancel.Token));
            EnableAfterImport = enable;
        });
        if (Imported is not null)
        {
            Close();
        }
    }

    // Liefert null, wenn der Nutzer die Auswahl abbricht. Das Entpackte bleibt dann für einen neuen Versuch liegen.
    private async Task<Mod?> ImportWithChoices(IProgress<double> progress)
    {
        var archive = _archive!;
        _unpacked ??= await Task.Run(() => _manager.Unpack(archive, progress, _cancel.Token));
        var installer = await Task.Run(() => _manager.OpenInstaller(_unpacked));
        var resolved = _analysis!;
        if (installer.VisibleSteps.Count == 0)
        {
            resolved = installer.Resolve(resolved);
        }
        else
        {
            var dialog = new FomodDialog(installer, resolved) { Owner = this };
            if (dialog.ShowDialog() != true)
            {
                ShowButtons(true);
                return null;
            }

            resolved = dialog.Result!;
        }

        Progress.IsIndeterminate = true;
        return await Task.Run(() => _manager.Import(_unpacked, resolved));
    }

    private async Task Run(Func<Task> action)
    {
        _busy = true;
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            Log.Write($"Import abgebrochen: {Path.GetFileName(_file)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write($"Import fehlgeschlagen: {Path.GetFileName(_file)}: {e}");
            ShowText("", e.Message, "");
        }
        finally
        {
            _busy = false;
            // Ohne Knopf zum Importieren gibt es nichts mehr abzubrechen.
            CancelButton.Content = ImportButton.Visibility == Visibility.Visible ? "Abbrechen" : "Schließen";
            Progress.IsIndeterminate = false;
            Progress.Visibility = Visibility.Collapsed;
            if (_cancel.IsCancellationRequested && Imported is null)
            {
                Close();
            }
        }
    }

    private void ShowText(string content, string hint, string skipped)
    {
        ContentText.Text = content;
        HintText.Text = hint;
        SkippedText.Text = skipped;
        foreach (var block in new[] { ContentText, HintText, SkippedText })
        {
            block.Visibility = block.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void ShowButtons(bool ready)
    {
        EnableButton.Visibility = ImportButton.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
    }

    // Während der Arbeit erst abbrechen und aufräumen lassen, danach schließt sich das Fenster selbst.
    protected override void OnClosing(CancelEventArgs e)
    {
        if (_busy)
        {
            _cancel.Cancel();
            CancelButton.IsEnabled = false;
            e.Cancel = true;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _archive?.Dispose();
        _unpacked?.Dispose();
        _cancel.Dispose();
        base.OnClosed(e);
    }
}
