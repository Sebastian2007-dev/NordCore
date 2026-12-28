using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Shell;
using System.Windows.Threading;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Zeigt, was in einem Archiv steckt, und importiert es auf Wunsch.</summary>
public partial class ImportDialog : Window
{
    private const int ShownFiles = 6;

    private readonly ModManager _manager;
    private readonly string _file;
    private Mod? _replaced;
    private readonly IReadOnlyList<string>? _choices;
    private readonly CancellationTokenSource _cancel = new();
    private ModArchive? _archive;
    private ModAnalysis? _analysis;
    private UnpackedMod? _unpacked;
    private IReadOnlyList<string> _unfitting = [];
    private bool _warned;
    private bool _busy;
    private bool _canCancel = true;
    private ImportWatch? _watch;

    /// <param name="replaced">Diese Mod wird neu installiert, statt eine weitere anzulegen.</param>
    /// <param name="choices">Vorgabe für den Auswahl-Installer, etwa aus einer Mod-Liste.</param>
    public ImportDialog(ModManager manager, string file, Mod? replaced = null, IReadOnlyList<string>? choices = null)
    {
        _choices = choices;
        InitializeComponent();
        _manager = manager;
        _file = file;
        _replaced = replaced;
        ShowReplaced();

        NameText.Text = Path.GetFileName(file);
        ShowText("Archiv wird gelesen …", "", "");
        ShowButtons(false);
        Progress.IsIndeterminate = true;
        Loaded += async (_, _) => await Analyze();
    }

    public Mod? Imported { get; private set; }

    public bool EnableAfterImport { get; private set; }

    /// <summary>Statt dieses Archivs soll ein anderes die Mod ersetzen, etwa eine neue Version.</summary>
    public bool WantsOtherArchive { get; private set; }

    private void ShowReplaced()
    {
        if (_replaced is not null)
        {
            Title = "Mod neu installieren";
            ImportButton.Content = "Neu installieren";
        }
    }

    private Task Analyze() => Run(async () =>
    {
        (_archive, _analysis, var unfitting) = await Task.Run(() =>
        {
            var archive = ModArchive.Open(_file);
            try
            {
                var analysis = ModAnalysis.Of(archive);
                return (archive, analysis, _manager.UnfittingPluginsIn(archive, analysis, _cancel.Token));
            }
            catch
            {
                archive.Dispose();
                throw;
            }
        });
        _unfitting = unfitting ?? [];
        _warned = _unfitting.Count > 0;
        // Eine .skmod kennt ihre Kennung: Eine andere Fassung ersetzt die vorhandene, statt doppelt dazustehen.
        _replaced ??= _manager.FindPackage(_analysis.Package);
        ShowReplaced();
        ShowAnalysis(_analysis);
    });

    private void ShowAnalysis(ModAnalysis analysis)
    {
        NameText.Text = analysis.Name;
        ReplacedText.Visibility = _replaced is null ? Visibility.Collapsed : Visibility.Visible;
        ReplacedText.Text = _replaced is null ? "" : $"Ersetzt „{_replaced.Name}“{(_replaced.Version is null ? "" : $" {_replaced.Version}")}. "
            + "Der Platz in der Liste bleibt erhalten, und die Mod ist weiter in denselben Profilen aktiv.";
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
            var unpacked = _archive!.Files.Sum(file => file.Size);
            ShowText(
                $"Bei dieser Mod kannst du auswählen, was installiert wird. NordCore entpackt sie zuerst ({ImportWatch.SizeOf(unpacked)}), danach folgen die Fragen."
                    + (unpacked > 500L << 20 ? "\nBei dieser Größe dauert das einen Moment." : ""),
                "", "");
            ShowButtons(true);
            return;
        }

        var size = analysis.Files.Sum(file => file.Size);
        var folders = analysis.Files.Where(file => file.Target.Contains('/') && !file.Target.StartsWith('@')).Select(file => file.Target.Split('/')[0].ToLowerInvariant())
            .Distinct().Order().ToList();
        var plugins = analysis.Plugins.ToList();
        ShowText(
            (analysis.Package?.Description is { } description ? description + "\n\n" : "") + $"{analysis.Files.Count} {(analysis.Files.Count == 1 ? "Datei" : "Dateien")}, {ImportWatch.SizeOf(size)}"
                + (plugins.Count == 0 ? "" : $"\nPlugins: {string.Join(", ", plugins)}")
                + (folders.Count == 0 ? "" : $"\nOrdner: {string.Join(", ", folders)}"),
            string.Join("\n", HintsOf(analysis)),
            analysis.Skipped.Count == 0 ? "" : $"Wird nicht übernommen ({analysis.Skipped.Count}):\n"
                + string.Join("\n", analysis.Skipped.Take(ShownFiles))
                + (analysis.Skipped.Count > ShownFiles ? "\n…" : ""));
        ShowButtons(true);
    }

    private IEnumerable<string> HintsOf(ModAnalysis analysis)
    {
        foreach (var hint in analysis.Hints)
        {
            yield return hint;
        }

        if (_unfitting.Count > 0)
        {
            yield return _manager.UnfittingHint(_unfitting);
        }

        if (analysis.NeedsSkse && _manager.ActiveSkse is null)
        {
            yield return "Diese Mod braucht SKSE, das in diesem Profil noch nicht aktiv ist. Du findest es unter „Werkzeuge“.";
        }

        if (SkMod.HasScripts(analysis.Files.Select(file => file.Target)) && !_manager.CanRunScripts)
        {
            yield return "Diese Mod hat Skripte für NordCore. In deiner Skyrim-Version kann NordCore sie noch nicht ausführen, zurzeit geht das nur mit 1.7.104.";
        }

        if (_manager.MissingPackagesFor(analysis.Package) is { Count: > 0 } missing)
        {
            yield return $"Diese Mod braucht noch: {string.Join(", ", missing)}. Das ist in diesem Profil nicht aktiv.";
        }

        if (analysis.Files.Select(file => file.Target).Where(ModAnalysis.IsHelper).Select(Path.GetFileName).ToList() is { Count: > 0 } helpers)
        {
            yield return $"Diese Mod bringt eigene Programme mit, die sie im Spiel selbst startet: {string.Join(", ", helpers)}. Importiere sie nur, wenn du der Quelle vertraust.";
        }

        if (analysis.HasAnimations)
        {
            yield return "Diese Mod bringt eigene Animationen mit. NordCore baut sie vor dem Start mit Pandora.";
        }
    }

    private void Other_Click(object sender, RoutedEventArgs e)
    {
        WantsOtherArchive = true;
        Close();
    }

    private void Enable_Click(object sender, RoutedEventArgs e) => StartImport(true);

    private void Import_Click(object sender, RoutedEventArgs e) => StartImport(false);

    private async void StartImport(bool enable)
    {
        ShowButtons(false);
        OtherButton.Visibility = Visibility.Collapsed;
        Progress.Visibility = Visibility.Visible;
        var progress = StartWatch();
        await Run(async () =>
        {
            Imported = _analysis!.HasInstaller
                ? await ImportWithChoices(progress)
                : await Task.Run(() => _replaced is null
                    ? _manager.Import(_archive!, _analysis, progress, _cancel.Token)
                    : _manager.Reinstall(_replaced, _archive!, _analysis, progress, _cancel.Token));
            EnableAfterImport = enable;
        });
        if (Imported is null)
        {
            return;
        }

        // Bei großen Archiven steht erst nach dem Entpacken fest, ob die Erweiterungen passen.
        if (!_warned && _manager.UnfittingPluginsOf(Imported) is { Count: > 0 } unfitting)
        {
            OtherButton.Visibility = Visibility.Collapsed;
            ShowButtons(false);
            CancelButton.Content = "Schließen";
            ShowText("Die Mod ist importiert.", _manager.UnfittingHint(unfitting), "");
            return;
        }

        Close();
    }

    // Liefert null, wenn der Nutzer die Auswahl abbricht. Das Entpackte bleibt dann für einen neuen Versuch liegen.
    private async Task<Mod?> ImportWithChoices(IProgress<ImportProgress> progress)
    {
        var archive = _archive!;
        _unpacked ??= await Task.Run(() => _manager.Unpack(archive, progress, _cancel.Token, _replaced));
        var installer = await Task.Run(() => _manager.OpenInstaller(_unpacked, _replaced, _choices));
        var resolved = _analysis!;
        if (installer.VisibleSteps.Count == 0)
        {
            resolved = installer.Resolve(resolved);
        }
        else
        {
            // Während der Auswahl wartet NordCore, dann soll keine Zeit laufen.
            StopWatch();
            var dialog = new FomodDialog(installer, resolved, WarnAbout) { Owner = this };
            if (dialog.ShowDialog() != true)
            {
                ShowButtons(true);
                return null;
            }

            resolved = dialog.Result!;
            progress = StartWatch();
        }

        return await Task.Run(() => _replaced is null
            ? _manager.Import(_unpacked, resolved, progress, _cancel.Token)
            : _manager.Reinstall(_replaced, _unpacked, resolved, progress, _cancel.Token));
    }

    private string? WarnAbout(ModAnalysis resolved)
    {
        var unfitting = _manager.UnfittingPluginsIn(_unpacked!, resolved);
        _warned = unfitting.Count > 0;
        return _warned ? _manager.UnfittingHint(unfitting) : null;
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
            StopWatch();
            OtherButton.Visibility = _replaced is null ? Visibility.Collapsed : Visibility.Visible;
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

    // Fragt den Stand regelmäßig ab. So läuft die Uhr sichtbar weiter, auch wenn gerade nichts Neues kommt.
    private ImportWatch StartWatch()
    {
        StopWatch();
        var watch = _watch = new ImportWatch(() => _manager.DeployProgress);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            if (_watch == watch)
            {
                ShowProgress(watch.Read(DateTime.UtcNow));
            }
            else
            {
                timer.Stop();
            }
        };
        timer.Start();
        ShowProgress(watch.Read(DateTime.UtcNow));
        return watch;
    }

    private void StopWatch()
    {
        _watch = null;
        ShowProgress(null);
        if (Owner?.TaskbarItemInfo is { } taskbar)
        {
            taskbar.ProgressState = TaskbarItemProgressState.None;
        }
    }

    internal void ShowProgress(ImportStatus? status)
    {
        _canCancel = status?.CanCancel ?? true;
        CancelButton.Visibility = _canCancel ? Visibility.Visible : Visibility.Hidden;
        if (status is { CanCancel: true } && _cancel.IsCancellationRequested)
        {
            status = new ImportStatus("Wird abgebrochen und aufgeräumt …", null, "", "", "", "");
        }

        foreach (var (block, text) in new[]
        {
            (StepText, status?.Step), (AmountText, status?.Amount), (TimeText, status?.Time), (FileText, status?.File), (PatienceText, status?.Patience),
        })
        {
            block.Text = text ?? "";
            block.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        if (status is null)
        {
            return;
        }

        Progress.IsIndeterminate = status.Share is null;
        Progress.Value = status.Share ?? 1;
        if (Owner is not null)
        {
            // Auch wenn NordCore verkleinert ist, zeigt die Taskleiste, wie weit es ist.
            Owner.TaskbarItemInfo ??= new TaskbarItemInfo();
            Owner.TaskbarItemInfo.ProgressState = status.Share is null ? TaskbarItemProgressState.Indeterminate : TaskbarItemProgressState.Normal;
            Owner.TaskbarItemInfo.ProgressValue = status.Share ?? 0;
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
        ImportButton.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        EnableButton.Visibility = ready && _replaced is null ? Visibility.Visible : Visibility.Collapsed;
    }

    // Während der Arbeit erst abbrechen und aufräumen lassen, danach schließt sich das Fenster selbst.
    protected override void OnClosing(CancelEventArgs e)
    {
        if (_busy)
        {
            if (_canCancel)
            {
                _cancel.Cancel();
                CancelButton.IsEnabled = false;
            }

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
