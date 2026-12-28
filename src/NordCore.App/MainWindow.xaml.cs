using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using NordCore.Core;

namespace NordCore.App;

public partial class MainWindow : Window
{
    private AppSettings _settings = AppSettings.Load(AppSettings.DefaultFile);
    private readonly GameSession _session = new();
    private readonly NexusService _nexus;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private GameInstallation? _game;
    private ProfileStore? _profiles;
    private bool _showingProfile;
    private bool _useSkse;
    private bool _soundApplied;
    private string? _startWarning;

    private DateTime _startedUtc;
    private readonly CancellationTokenSource _closing = new();
    private bool _waitingForSteam;

    public MainWindow(NexusService nexus)
    {
        InitializeComponent();
        _nexus = nexus;
        nexus.Downloads.Changed += () => Dispatcher.BeginInvoke(ShowDownloads);
        ShowDownloads();
        LoadArtwork();
        ShowSound();
        ShowGame();
        ContentRendered += (_, _) => RestoreOrScan();
        _timer.Tick += (_, _) => UpdateSession();
        _timer.Start();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_nexus.Downloads.IsBusy)
        {
            e.Cancel = new ConfirmDialog(
                "Download läuft", "NordCore lädt gerade noch von Nexus. Trotzdem beenden?",
                "Der Download geht dann verloren und muss auf der Nexus-Seite neu gestartet werden.", "Beenden") { Owner = this }.ShowDialog() != true;
        }

        if (!e.Cancel)
        {
            _nexus.Downloads.CancelAll();
            _closing.Cancel();
        }
    }

    /// <summary>Ein weiterer Start von NordCore: nach vorn holen und einen Nexus-Link oder eine .skmod-Datei übernehmen.</summary>
    public void Receive(string? link)
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        if (link is null)
        {
            return;
        }

        if (SkMod.IsPackage(link))
        {
            if (OwnedWindows.Count == 0 && IsEnabled && _game is not null && _session.State == GameState.Idle)
            {
                Dispatcher.BeginInvoke(() => OpenMods([link]));
            }
            else
            {
                MessageText.Text = _game is null ? "Wähle zuerst deinen Spielordner aus und öffne die Mod dann noch einmal."
                    : _session.State != GameState.Idle ? "Skyrim läuft gerade. Öffne die Mod nach dem Spielen noch einmal."
                    : "Schließ zuerst das offene Fenster und öffne die Mod dann noch einmal.";
            }

            return;
        }

        try
        {
            _ = _nexus.Downloads.Add(NexusLink.Parse(link));
            MessageText.Text = "Nexus-Download angenommen. Du findest ihn unter „Downloads“.";
        }
        catch (InvalidDataException e)
        {
            MessageText.Text = e.Message;
            return;
        }

        // Ist schon ein Fenster offen, zählt dort der Knopf „Downloads“ mit.
        if (OwnedWindows.Count == 0 && IsEnabled && _game is not null && _session.State == GameState.Idle)
        {
            Dispatcher.BeginInvoke(() => Downloads_Click(this, new RoutedEventArgs()));
        }
    }

    private void ShowDownloads() => DownloadsButton.Content = DownloadsDialog.ButtonText(_nexus.Downloads);

    private void Downloads_Click(object sender, RoutedEventArgs e) => OpenManager((manager, _) => new DownloadsDialog(manager, _nexus));

    // Maximierte Fenster ragen unter Windows ein Stück über den Bildschirm hinaus.
    protected override void OnStateChanged(EventArgs e)
    {
        Backdrop.Margin = new Thickness(WindowState == WindowState.Maximized ? 8 : 0);
        base.OnStateChanged(e);
    }

    // Ohne Bild bleibt der dunkle Verlauf aus dem XAML stehen.
    private void LoadArtwork()
    {
        if (SteamArtwork.FindHero(GameScanner.SteamRoot) is not { } file)
        {
            return;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(Path.GetFullPath(file));
            image.EndInit();
            Backdrop.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Right };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FormatException)
        {
            Log.Write($"Titelbild nicht lesbar: {file}: {e.Message}");
        }
    }

    private void RestoreOrScan()
    {
        if (_settings.GameFolder is not { } folder)
        {
            ScanForGame();
            return;
        }

        _game = GameInstallation.Inspect(folder, out var error);
        ShowGame();
        if (_game is null)
        {
            // Nicht still auf eine andere Installation wechseln.
            MessageText.Text = $"Der gespeicherte Spielordner ist nicht mehr gültig. {error} Du kannst ihn unter „Optionen“ ändern.";
        }
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_game is not { } game)
        {
            return;
        }

        if (SteamClient.IsMissingFor(game) && !await StartSteam())
        {
            return;
        }

        if (!await SyncMods("Skyrim wurde nicht gestartet", starting: true))
        {
            return;
        }

        var error = GameLauncher.Start(game, _useSkse);
        MessageText.Text = error ?? _startWarning ?? "";
        ReportButton.Visibility = Visibility.Collapsed;
        if (error is null)
        {
            _session.BeginStart(DateTime.UtcNow);
        }

        ShowState();
    }

    private async Task<bool> StartSteam()
    {
        _waitingForSteam = true;
        MessageText.Text = "Steam wird gestartet. Fragt es nach einer Anmeldung, melde dich dort an.";
        ShowState();
        string? error;
        try
        {
            error = await SteamClient.StartAsync(_closing.Token);
        }
        catch (OperationCanceledException)
        {
            // NordCore wurde inzwischen geschlossen.
            return false;
        }
        finally
        {
            _waitingForSteam = false;
        }

        MessageText.Text = error ?? "";
        ShowState();
        // In der Wartezeit kann das Spiel schon anders gestartet worden sein.
        return error is null && _session.State == GameState.Idle;
    }

    private async void Profiles_Click(object sender, RoutedEventArgs e)
    {
        if (!RequireGameSettings())
        {
            return;
        }

        LoadProfiles();
        if (_profiles is not null && _game is not null)
        {
            var before = _profiles.Active.Id;
            new ProfilesDialog(_profiles, _game, _settings.ActivateNewProfiles) { Owner = this }.ShowDialog();
            ShowProfile();
            if (_profiles.Active.Id != before)
            {
                await SyncMods("Die Mods des Profils konnten nicht eingesetzt werden");
            }
        }
    }

    // Bringt den Spielordner auf den Stand des aktiven Profils. Ohne Profil gibt es auch keine Mods.
    private async Task<bool> SyncMods(string failure, bool starting = false)
    {
        _useSkse = false;
        if (_game is not { } game || _profiles is not { } profiles)
        {
            return true;
        }

        IsEnabled = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        try
        {
            var manager = await Task.Run(() => ModManager.Open(game, profiles));
            if (starting && manager.MissingAnimationTool is PandoraTool tool
                && new PandoraDialog(tool) { Owner = this }.ShowDialog() != true)
            {
                MessageText.Text = $"{failure}: Eine aktive Mod braucht Pandora für ihre Bewegungsabläufe.";
                return false;
            }

            if (starting)
            {
                MessageText.Text = await Task.Run(() => (manager.BodyOutdated, manager.AnimationsOutdated)) switch
                {
                    (true, true) => "Körper und Animationen werden gebaut …",
                    (true, false) => "Körper werden gebaut …",
                    (false, true) => "Animationen werden gebaut …",
                    _ => "",
                };
            }

            // Bei großen Mods dauert der Austausch, dann soll man sehen, dass es weitergeht.
            var text = MessageText.Text;
            timer.Tick += (_, _) => MessageText.Text = manager.DeployProgress is { } progress
                ? $"Dateien im Spiel werden ausgetauscht: {ImportWatch.CountOf(progress.Done, progress.Total)}"
                : text;
            timer.Start();
            _useSkse = await Task.Run(() =>
            {
                if (starting && manager.Mods.Any(entry => entry.Enabled))
                {
                    manager.Rules?.Refresh(TimeSpan.FromSeconds(5)).Wait();
                }

                manager.Sync(build: starting);
                _startWarning = starting ? manager.BeginPlay() : null;
                if (starting && manager.ModsWithUnfittingPlugins is { Count: > 0 } unfitting)
                {
                    _startWarning = string.Join("\n", new[]
                    {
                        _startWarning,
                        $"Läuft nicht oder nur teilweise, weil die Ausgabe nicht zu deiner Skyrim-Version passt: {string.Join(", ", unfitting.Take(3).Select(mod => $"„{mod.Name}“"))}{(unfitting.Count > 3 ? $" und {unfitting.Count - 3} weitere" : "")}.",
                    }.OfType<string>());
                }

                return manager.ActiveSkse is not null;
            });
            MessageText.Text = text;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write($"Mods nicht abgeglichen: {e}");
            timer.Stop();
            MessageText.Text = $"{failure}: {e.Message}";
            return false;
        }
        finally
        {
            timer.Stop();
            IsEnabled = true;
        }
    }

    private void Mods_Click(object sender, RoutedEventArgs e) => OpenMods([]);

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = SelectionPanel.IsEnabled && ModsButton.IsEnabled && ModsDialog.DroppedFiles(e).Count > 0
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    // Erst den Drop beenden, sonst bleibt der Explorer blockiert, solange das Fenster offen ist.
    private void Window_Drop(object sender, DragEventArgs e)
    {
        var files = ModsDialog.DroppedFiles(e);
        Dispatcher.BeginInvoke(() => OpenMods(files));
    }

    private void OpenMods(IReadOnlyList<string> archives) => OpenManager((manager, profile) => new ModsDialog(manager, _nexus, profile, archives));

    private void Tools_Click(object sender, RoutedEventArgs e) => OpenManager((manager, profile) => new ToolsDialog(manager, profile));

    private void OpenManager(Func<ModManager, string, Window> create)
    {
        if (!RequireGameSettings())
        {
            return;
        }

        LoadProfiles();
        if (_game is null || _profiles is null)
        {
            return;
        }

        try
        {
            var dialog = create(ModManager.Open(_game, _profiles), $"Profil: {_profiles.Active.Name}");
            dialog.Owner = this;
            dialog.ShowDialog();
            // Aus einer Mod-Liste kann ein neues Profil entstanden sein.
            ShowProfile();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write($"Mods nicht lesbar: {e}");
            MessageText.Text = $"Die Mods konnten nicht geladen werden: {e.Message}";
        }
    }

    // Vor dem allerersten Spielstart gibt es noch keine Dateien, aus denen ein Profil entstehen kann.
    private void LoadProfiles()
    {
        _profiles = null;
        if (_game is not null && GraphicsSettings.Exist(GraphicsSettings.SettingsFolder(_game.Store)))
        {
            try
            {
                _profiles = ProfileStore.Open(_game.Store);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Log.Write($"Profile nicht lesbar: {e}");
                MessageText.Text = $"Die Profile konnten nicht geladen werden: {e.Message}";
            }
        }

        ShowProfile();
    }

    private void ShowProfile()
    {
        _showingProfile = true;
        ProfilePicker.ItemsSource = _profiles?.Profiles.ToList();
        ProfilePicker.SelectedItem = _profiles?.Active;
        ProfilePicker.Visibility = _profiles is null ? Visibility.Collapsed : Visibility.Visible;
        _showingProfile = false;
    }

    private async void ProfilePicker_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_showingProfile || _profiles is not { } profiles || ProfilePicker.SelectedItem is not Profile target)
        {
            return;
        }

        MessageText.Text = "";
        if (GameLauncher.IsGameRunning())
        {
            // Skyrim schreibt beim Beenden in dieselben Dateien.
            MessageText.Text = "Skyrim läuft gerade. Beende das Spiel, bevor du das Profil wechselst.";
            ShowProfile();
            return;
        }

        try
        {
            profiles.Activate(target);
            Log.Write($"Profil aktiviert: {target.Name}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write($"Profilwechsel fehlgeschlagen: {ex}");
            MessageText.Text = $"Das Profil konnte nicht gewechselt werden: {ex.Message}";
            ShowProfile();
            return;
        }

        await SyncMods("Die Mods des Profils konnten nicht eingesetzt werden");
    }

    private bool RequireGameSettings()
    {
        if (_game is null)
        {
            return false;
        }

        MessageText.Text = GraphicsSettings.Exist(GraphicsSettings.SettingsFolder(_game.Store))
            ? ""
            : "Skyrim hat noch keine Einstellungsdateien. Klicke einmal auf Spielen, dann legt der Bethesda-Launcher sie an.";
        return MessageText.Text.Length == 0;
    }

    private GraphicsSettings? LoadGraphics() => _game is not null && GraphicsSettings.Exist(GraphicsSettings.SettingsFolder(_game.Store))
        ? GraphicsSettings.Load(_game.Folder, GraphicsSettings.SettingsFolder(_game.Store), DisplayModes.Primary())
        : null;

    private void UpdateSession()
    {
        var before = _session.State;
        var message = _session.Update(GameLauncher.IsGameRunning(), GameLauncher.IsLauncherOpen(), DateTime.UtcNow);
        ApplySound();
        if (_session.State == before)
        {
            return;
        }

        if (_session.State == GameState.Running)
        {
            _startedUtc = GameLauncher.GameStartedUtc() ?? DateTime.UtcNow;
        }
        else if (before == GameState.Running)
        {
            ShowReport(_startedUtc, DateTime.UtcNow);
        }

        Log.Write($"Spielstatus: {before} -> {_session.State}. {message}");
        MessageText.Text = message ?? (_session.State == GameState.Running ? _startWarning : null) ?? "";
        ShowState();
    }

    private async void ShowReport(DateTime startedUtc, DateTime endedUtc)
    {
        if (_game is not { } game || _profiles is not { } profiles)
        {
            return;
        }

        // Windows und Mods wie Crash Logger schreiben ihre Berichte manchmal erst kurz nach dem Ende.
        await Task.Delay(TimeSpan.FromSeconds(3));
        try
        {
            var report = await Task.Run(() => ModManager.Open(game, profiles).EndPlay(
                startedUtc, endedUtc, Path.Combine(GraphicsSettings.SettingsFolder(game.Store), "SKSE")));
            if (report.HasProblems && _session.State == GameState.Idle)
            {
                MessageText.Text = report.Crashed ? "Skyrim ist abgestürzt. NordCore hat Hinweise dazu gesammelt." : "Beim letzten Spiel lief nicht alles richtig.";
                ReportButton.Visibility = Visibility.Visible;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write($"Kein Spielbericht: {e}");
        }
    }

    private void Report_Click(object sender, RoutedEventArgs e)
    {
        OpenManager((manager, _) => new ReportDialog(manager));
        ReportButton.Visibility = Visibility.Collapsed;
    }

    private void Sound_Click(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { MuteGame = SoundSwitch.IsChecked != true };
        _soundApplied = false;
        SaveSettings();
        ShowSound();
        ApplySound();
    }

    private void ShowSound()
    {
        SoundSwitch.IsChecked = !_settings.MuteGame;
        SoundSwitch.Content = _settings.MuteGame ? "Spiel stumm" : "Spielton an";
    }

    // Skyrim meldet seinen Ton erst nach dem Start an, manchmal auch neu, etwa nach dem Wechsel des Kopfhörers.
    // Stumm wird deshalb laufend geprüft. Laut wird nur einmal gesetzt, danach gilt der Mixer von Windows.
    private void ApplySound()
    {
        if (_session.State != GameState.Running)
        {
            _soundApplied = false;
        }
        else if (_settings.MuteGame || !_soundApplied)
        {
            _soundApplied = GameSound.SetMuted(GameLauncher.GameProcessIds(), _settings.MuteGame);
        }
    }

    private void ShowState()
    {
        var idle = _session.State == GameState.Idle && !_waitingForSteam;
        PlayButton.Content = _session.State switch
        {
            GameState.Idle when _waitingForSteam => "Steam startet …",
            GameState.Starting => "Wird gestartet …",
            GameState.Running => "Skyrim läuft",
            _ => "Spielen",
        };
        PlayButton.IsEnabled = _game is not null && idle;
        ProfilesButton.IsEnabled = _game is not null && !_waitingForSteam;
        ModsButton.IsEnabled = DownloadsButton.IsEnabled = ToolsButton.IsEnabled = _game is not null && !_waitingForSteam;
        ProfilePicker.IsEnabled = idle;
        SelectionPanel.IsEnabled = idle;
    }

    private void Options_Click(object sender, RoutedEventArgs e)
    {
        string SaveActivateNewProfiles(bool activate)
        {
            MessageText.Text = "";
            _settings = _settings with { ActivateNewProfiles = activate };
            SaveSettings();
            return MessageText.Text;
        }

        string Report(Action action)
        {
            action();
            return MessageText.Text;
        }

        new OptionsDialog(() => _game, LoadGraphics, () => Report(ScanForGame), () => Report(BrowseForGame), _nexus,
            _settings.ActivateNewProfiles, SaveActivateNewProfiles) { Owner = this }.ShowDialog();
    }

    private void BrowseForGame()
    {
        var dialog = new OpenFolderDialog { Title = "Skyrim-Ordner auswählen (enthält SkyrimSE.exe)" };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        if (GameInstallation.Inspect(dialog.FolderName, out var error) is { } game)
        {
            UseGame(game);
        }
        else
        {
            MessageText.Text = error;
        }
    }

    private void ScanForGame()
    {
        var found = GameScanner.Scan();
        if (found.Count == 0)
        {
            MessageText.Text = GameScanner.HasLegendaryEdition()
                ? "Gefunden wurde nur Skyrim Legendary Edition (LE) von 2011. NordCore unterstützt Special Edition (SE) und Anniversary Edition (AE)."
                : "Skyrim wurde bei Steam und GOG nicht gefunden. Wähle den Ordner unter „Optionen“ selbst aus.";
            return;
        }

        if (found.Count == 1)
        {
            UseGame(found[0]);
            return;
        }

        var dialog = new StoreDialog { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            UseGame(found.First(game => game.Store == dialog.SelectedStore));
        }
    }

    private void UseGame(GameInstallation game)
    {
        _game = game;
        ShowGame();

        _settings = _settings with { GameFolder = game.Folder };
        SaveSettings();
    }

    private void SaveSettings()
    {
        try
        {
            _settings.Save(AppSettings.DefaultFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageText.Text = $"Die Einstellung konnte nicht gespeichert werden: {e.Message}";
        }
    }

    private void ShowGame()
    {
        MessageText.Text = "";
        ShowState();
        LoadProfiles();
        if (_game is null)
        {
            EditionText.Text = "Kein Skyrim ausgewählt";
            return;
        }

        EditionText.Text = _game.Edition switch
        {
            GameEdition.Special => "Skyrim Special Edition",
            GameEdition.Anniversary => "Skyrim Anniversary Edition",
            _ => "Skyrim",
        };
        // Technische Angaben braucht nur die Fehlersuche, nicht die Oberfläche.
        Log.Write($"NordCore {AppInfo.Version}, {EditionText.Text} {_game.Version}, {_game.Store}, {_game.Folder}");
    }
}
