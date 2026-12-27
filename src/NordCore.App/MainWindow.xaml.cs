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

    public MainWindow()
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        LoadArtwork();
        VersionText.Text = $"Version {AppInfo.Version}";
        ShowGame();
        ContentRendered += (_, _) => RestoreOrScan();
        _timer.Tick += (_, _) => UpdateSession();
        _timer.Start();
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
            Backdrop.Background = new ImageBrush(image)
            {
                Stretch = Stretch.UniformToFill,
                AlignmentX = AlignmentX.Right,
                // Rückt den Helm nach rechts, neben die Schrift.
                RelativeTransform = new TranslateTransform(0.18, 0),
            };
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

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_game is null)
        {
            return;
        }

        MessageText.Text = GameLauncher.Start(_game) ?? "";
        if (MessageText.Text.Length == 0)
        {
            _session.BeginStart(DateTime.UtcNow);
        }

        ShowState();
    }

    private void Graphics_Click(object sender, RoutedEventArgs e)
    {
        if (_game is null)
        {
            return;
        }

        var folder = GraphicsSettings.SettingsFolder(_game.Store);
        if (!GraphicsSettings.Exist(folder))
        {
            MessageText.Text = "Skyrim hat noch keine Einstellungsdateien. Klicke einmal auf Spielen, dann legt der Bethesda-Launcher sie an.";
            return;
        }

        try
        {
            var settings = GraphicsSettings.Load(_game.Folder, folder, DisplayModes.Primary());
            MessageText.Text = "";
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
