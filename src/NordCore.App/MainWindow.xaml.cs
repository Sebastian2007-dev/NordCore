using System.IO;
using System.Windows;
using Microsoft.Win32;
using NordCore.Core;

namespace NordCore.App;

public partial class MainWindow : Window
{
    private AppSettings _settings = AppSettings.Load(AppSettings.DefaultFile);
    private GameInstallation? _game;

    public MainWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Version {AppInfo.Version}";
        ShowGame();
        ContentRendered += (_, _) => RestoreOrScan();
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
