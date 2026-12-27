using System.ComponentModel;
using System.IO;
using System.Windows;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Lädt Pandora nach Zustimmung herunter. DialogResult ist true, sobald es bereitsteht.</summary>
public partial class PandoraDialog : Window
{
    private readonly PandoraTool _tool;
    private readonly CancellationTokenSource _cancel = new();
    private bool _busy;

    public PandoraDialog(PandoraTool tool)
    {
        InitializeComponent();
        _tool = tool;
        SizeText.Text = $"Pandora {tool.Version}, etwa {PandoraTool.DownloadMegabytes} MB, von der offiziellen Projektseite auf GitHub.";
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        _busy = true;
        InstallButton.Visibility = Visibility.Collapsed;
        ErrorText.Visibility = Visibility.Collapsed;
        Progress.Visibility = Visibility.Visible;
        var progress = new Progress<double>(value =>
        {
            Progress.Value = value;
            Progress.IsIndeterminate = value >= 1;
        });
        var done = false;
        try
        {
            await Task.Run(() => _tool.Install(progress, _cancel.Token));
            done = true;
        }
        catch (OperationCanceledException)
        {
            Log.Write("Pandora-Download abgebrochen.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write($"Pandora nicht eingerichtet: {ex}");
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }

        _busy = false;
        Progress.Visibility = Visibility.Collapsed;
        InstallButton.Visibility = Visibility.Visible;
        if (done)
        {
            DialogResult = true;
        }
        else if (_cancel.IsCancellationRequested)
        {
            Close();
        }
    }

    // Während des Downloads erst abbrechen und aufräumen lassen, danach schließt sich das Fenster selbst.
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
        _cancel.Dispose();
        base.OnClosed(e);
    }
}
