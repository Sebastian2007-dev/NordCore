using System.IO;
using System.Windows;
using System.Windows.Controls;
using NordCore.Core;

namespace NordCore.App;

public partial class ProfilesDialog : Window
{
    private readonly ProfileStore _store;
    private readonly GameInstallation _game;
    private readonly bool _activateNew;

    /// <param name="activateNew">Neue Profile werden sofort aktiv.</param>
    public ProfilesDialog(ProfileStore store, GameInstallation game, bool activateNew)
    {
        InitializeComponent();
        _store = store;
        _game = game;
        _activateNew = activateNew;
        ShowProfiles(store.Active);
    }

    private Profile Selected => _store.Profiles[ProfileList.SelectedIndex];

    private void ShowProfiles(Profile selected)
    {
        ProfileList.Items.Clear();
        foreach (var profile in _store.Profiles)
        {
            ProfileList.Items.Add(profile.Name);
        }

        ProfileList.SelectedIndex = _store.Profiles.ToList().FindIndex(profile => profile.Id == selected.Id);
    }

    private void Profile_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ProfileList.SelectedIndex >= 0)
        {
            ErrorText.Text = "";
            Try(ShowDetails);
        }
    }

    private void ShowDetails()
    {
        var active = Selected.Id == _store.Active.Id;
        NameText.Text = Selected.Name;
        StatusText.Text = active ? "Aktives Profil" : "Nicht aktiv";
        ActivateButton.IsEnabled = !active;
        DeleteButton.IsEnabled = !active;
        // Kopieren lässt sich nur der Stand, der gerade im Spiel liegt.
        CopyButton.IsEnabled = active;
        var own = _store.HasOwnSaves(Selected);
        SavesSwitch.IsChecked = own;
        SavesSwitch.Content = own ? "Ein" : "Aus";
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new NameDialog("Neues Profil", "", name => _store.CheckName(name)) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            Change(() => ShowNew(ModManager.Open(_game, _store).CreateProfile(dialog.EnteredName)));
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new NameDialog("Profil kopieren", "", name => _store.CheckName(name)) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            Change(() => ShowNew(_store.Create(dialog.EnteredName)));
        }
    }

    private void ShowNew(Profile profile)
    {
        // Auch wenn der Wechsel scheitert, gibt es das neue Profil schon.
        ShowProfiles(profile);
        if (_activateNew)
        {
            _store.Activate(profile);
            Log.Write($"Profil aktiviert: {profile.Name}");
            ShowDetails();
        }
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        var profile = Selected;
        var dialog = new NameDialog("Profil umbenennen", profile.Name, name => _store.CheckName(name, profile)) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            Change(() =>
            {
                _store.Rename(profile, dialog.EnteredName);
                ShowProfiles(profile);
            });
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var profile = Selected;
        var dialog = new ConfirmDialog(
            "Profil löschen",
            $"Profil „{profile.Name}“ mit seinen Einstellungen löschen?",
            "Vorhandene Spielstände bleiben auf der Festplatte.",
            "Löschen") { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            Change(() =>
            {
                _store.Delete(profile);
                ShowProfiles(_store.Active);
            });
        }
    }

    private void Activate_Click(object sender, RoutedEventArgs e) => Change(() =>
    {
        _store.Activate(Selected);
        Log.Write($"Profil aktiviert: {Selected.Name}");
        ShowDetails();
    });

    private void Saves_Click(object sender, RoutedEventArgs e)
    {
        Change(() => _store.SetOwnSaves(Selected, SavesSwitch.IsChecked == true));
        // Auch nach einem Fehler den tatsächlichen Zustand zeigen.
        Try(ShowDetails);
    }

    // Skyrim schreibt beim Beenden in dieselben Dateien, deshalb nie während des Spiels ändern.
    private void Change(Action action)
    {
        ErrorText.Text = "";
        if (GameLauncher.IsGameRunning())
        {
            ErrorText.Text = "Skyrim läuft gerade. Beende das Spiel, bevor du Profile änderst.";
            return;
        }

        Try(action);
    }

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write($"Profiländerung fehlgeschlagen: {e}");
            ErrorText.Text = $"Das hat nicht geklappt: {e.Message}";
        }
    }
}
