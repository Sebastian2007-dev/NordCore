using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Sicherungen der Spielstände des aktiven Profils.</summary>
public partial class SavesDialog : ManagerDialog
{
    private IReadOnlyList<SaveBackup> _backups = [];

    public SavesDialog(ModManager manager)
        : base(manager)
    {
        InitializeComponent();
        ShowState(null);
    }

    protected override TextBlock ErrorBlock => ErrorText;

    protected override void ShowState(string? selectedId)
    {
        _backups = Manager.Saves?.List() ?? [];
        BackupList.Items.Clear();
        foreach (var backup in _backups)
        {
            var item = new StackPanel();
            item.Children.Add(new TextBlock { Text = $"{backup.Created:dd.MM.yyyy HH:mm}" });
            item.Children.Add(new TextBlock { Text = backup.Reason, FontSize = 16, Foreground = (Brush)FindResource("IceBrush") });
            var entry = new ListBoxItem { Content = item };
            AutomationProperties.SetName(entry, $"{backup.Created:dd.MM.yyyy HH:mm}, {backup.Reason}");
            BackupList.Items.Add(entry);
        }

        EmptyText.Visibility = _backups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DetailPanel.Visibility = _backups.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        BackupList.SelectedIndex = _backups.Count == 0 ? -1 : 0;
    }

    private void Backup_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (BackupList.SelectedIndex < 0)
        {
            return;
        }

        var backup = _backups[BackupList.SelectedIndex];
        NameText.Text = $"{backup.Created:dd.MM.yyyy HH:mm}";
        SourceText.Text = backup.Reason;
        ContentText.Text = $"{(backup.Saves == 1 ? "1 Spielstand" : $"{backup.Saves} Spielstände")}, {backup.Size / 1024.0 / 1024.0:0} MB\nDer neueste ist vom {backup.Newest:dd.MM.yyyy HH:mm}.";
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        var known = _backups.Count;
        SaveBackup? created = null;
        Change(null, () => created = Manager.Saves?.Create(Manager.SaveFolder, "Von Hand"), () =>
        {
            if (created is null)
            {
                ErrorText.Text = known == 0 ? "In diesem Profil gibt es noch keine Spielstände." : "Deine neuesten Spielstände sind schon gesichert.";
            }
        });
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        var backup = _backups[BackupList.SelectedIndex];
        var replaced = SaveBackups.Replaced(backup, Manager.SaveFolder).Count(file => file.EndsWith(".ess", StringComparison.OrdinalIgnoreCase));
        var dialog = new ConfirmDialog(
            "Spielstände zurückholen", $"Die Spielstände vom {backup.Created:dd.MM.yyyy HH:mm} zurückholen?",
            replaced == 0 ? "Deine jetzigen Spielstände bleiben alle erhalten."
                : $"{(replaced == 1 ? "1 Spielstand hat" : $"{replaced} Spielstände haben")} denselben Namen und werden ersetzt. NordCore sichert sie vorher.",
            "Zurückholen") { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            Change(null, () => Manager.Saves!.Restore(backup, Manager.SaveFolder));
        }
    }
}
