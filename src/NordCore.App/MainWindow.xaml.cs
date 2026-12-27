using System.IO;
using System.Windows;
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
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private GameInstallation? _game;
    private ProfileStore? _profiles;

    public MainWindow()
    {
        InitializeComponent();
        LoadArtwork();
        VersionText.Text = $"Version {AppInfo.Version}";
        ShowGame();
        ContentRendered += (_, _) => RestoreOrScan();
        _timer.Tick += (_, _) => UpdateSession();
        _timer.Start();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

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
            MessageText.Text = $"Der gespeicherte Spielordner ist nicht mehr gültig. {error}";
        }
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_game is not { } game)
        {
            return;
        }

        if (!await SyncMods("Skyrim wurde nicht gestartet"))
        {
            return;
        }

        MessageText.Text = GameLauncher.Start(game) ?? "";
        if (MessageText.Text.Length == 0)
        {
            _session.BeginStart(DateTime.UtcNow);
        }

        ShowState();
    }

    private async void Profiles_Click(object sender, RoutedEventArgs e)
    {
        if (!RequireGameSettings())
        {
            return;
        }

        LoadProfiles();
        if (_profiles is not null)
        {
            var before = _profiles.Active.Id;
            new ProfilesDialog(_profiles) { Owner = this }.ShowDialog();
            ShowProfile();
            if (_profiles.Active.Id != before)
            {
                await SyncMods("Die Mods des Profils konnten nicht eingesetzt werden");
            }
        }
    }

    // Bringt den Spielordner auf den Stand des aktiven Profils. Ohne Profil gibt es auch keine Mods.
    private async Task<bool> SyncMods(string failure)
    {
        if (_game is not { } game || _profiles is not { } profiles)
        {
            return true;
        }

        IsEnabled = false;
        try
        {
            await Task.Run(() => ModManager.Open(game, profiles).Sync());
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write($"Mods nicht abgeglichen: {e}");
            MessageText.Text = $"{failure}: {e.Message}";
            return false;
        }
        finally
        {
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

    private void OpenMods(IReadOnlyList<string> archives)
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
            new ModsDialog(ModManager.Open(_game, _profiles), _profiles.Active.Name, archives) { Owner = this }.ShowDialog();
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

    private void ShowProfile() => ProfileText.Text = _profiles is null ? "" : $"Profil: {_profiles.Active.Name}";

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

    private void Graphics_Click(object sender, RoutedEventArgs e)
    {
        if (_game is null || !RequireGameSettings())
        {
            return;
        }

        try
        {
            var settings = GraphicsSettings.Load(
                _game.Folder, GraphicsSettings.SettingsFolder(_game.Store), DisplayModes.Primary());
            new GraphicsDialog(settings) { Owner = this }.ShowDialog();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Log.Write($"Grafikoptionen nicht lesbar: {ex}");
            MessageText.Text = $"Die Grafikoptionen konnten nicht gelesen werden: {ex.Message}";
        }
    }

    private void UpdateSession()
    {
        var before = _session.State;
        var message = _session.Update(GameLauncher.IsGameRunning(), GameLauncher.IsLauncherOpen(), DateTime.UtcNow);
        if (_session.State == before)
        {
            return;
        }

        Log.Write($"Spielstatus: {before} -> {_session.State}. {message}");
        MessageText.Text = message ?? "";
        ShowState();
    }

    private void ShowState()
    {
        PlayButton.Content = _session.State switch
        {
            GameState.Starting => "Wird gestartet …",
            GameState.Running => "Skyrim läuft",
            _ => "Spielen",
        };
        PlayButton.IsEnabled = _game is not null && _session.State == GameState.Idle;
        GraphicsButton.IsEnabled = _game is not null;
        ProfilesButton.IsEnabled = _game is not null;
        ModsButton.IsEnabled = _game is not null;
        SelectionPanel.IsEnabled = _session.State == GameState.Idle;
    }

    private void Scan_Click(object sender, RoutedEventArgs e) => ScanForGame();

    private void Browse_Click(object sender, RoutedEventArgs e)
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
            MessageText.Text = "Skyrim wurde bei Steam und GOG nicht gefunden. Bitte wähle den Ordner selbst aus.";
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
        try
        {
            _settings.Save(AppSettings.DefaultFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageText.Text = $"Die Auswahl konnte nicht gespeichert werden: {e.Message}";
        }
    }

    private void ShowGame()
    {
        MessageText.Text = "";
        ShowState();
        LoadProfiles();
        if (_game is null)
        {
            GameText.Text = "Kein Skyrim ausgewählt";
            FolderText.Text = "";
            return;
        }

        var store = _game.Store switch
        {
            GameStore.Steam => "Steam",
            GameStore.Gog => "GOG",
            _ => "Store unbekannt",
        };
        GameText.Text = $"Skyrim {_game.Version?.ToString() ?? "(Version unbekannt)"} · {store}";
        FolderText.Text = _game.Folder;
    }
}
