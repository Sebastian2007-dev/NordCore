using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Führt zum offiziellen Download und übernimmt das Archiv, sobald es im Download-Ordner liegt.</summary>
public partial class SkseDialog : Window
{
    private readonly Version? _game;
    private readonly SkseDownloads _downloads;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };

    public SkseDialog(Version? game)
    {
        InitializeComponent();
        _game = game;
        _downloads = new SkseDownloads(Skse.DownloadFolder, game);
        VersionText.Text = game is null ? "" : $"Du brauchst die Ausgabe für Skyrim {game.ToString(3)}.";
        StatusText.Text = "NordCore wartet auf den Download und erkennt ihn von selbst.";
        _timer.Tick += async (_, _) => await Look();
        Loaded += async (_, _) => await Look();
        Closed += (_, _) => _timer.Stop();
    }

    public string? Archive { get; private set; }

    private async Task Look()
    {
        _timer.Stop();
        var found = await Task.Run(_downloads.Find);
        if (!IsVisible)
        {
            return;
        }

        if (found is null)
        {
            _timer.Start();
        }
        else
        {
            Use(found);
        }
    }

    private void Use(string archive)
    {
        Archive = archive;
        DialogResult = true;
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var page = Skse.DownloadPage(_game);
        try
        {
            Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception ex)
        {
            Log.Write($"Browser nicht geöffnet: {ex.Message}");
            StatusText.Text = $"Der Browser ließ sich nicht öffnen. Die Adresse lautet: {page}";
        }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "SKSE-Archiv auswählen", Filter = "Archive (*.7z;*.zip;*.rar)|*.7z;*.zip;*.rar" };
        if (dialog.ShowDialog(this) == true && IsVisible)
        {
            Use(dialog.FileName);
        }
    }
}
