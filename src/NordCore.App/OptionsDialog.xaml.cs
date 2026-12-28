using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Alle Einstellungen: Grafik, Spielordner, Profile und Nexus.</summary>
public partial class OptionsDialog : Window
{
    private const string Custom = "Eigene Einstellung";
    private const double ControlWidth = 250;
    private static readonly Geometry LeftArrow = Geometry.Parse("M8,0 L8,12 L0,6 Z");
    private static readonly Geometry RightArrow = Geometry.Parse("M0,0 L0,12 L8,6 Z");

    private static readonly (GraphicsCategory Category, string Name)[] Categories =
    [
        (GraphicsCategory.Image, "Bild"),
        (GraphicsCategory.Light, "Licht & Schatten"),
        (GraphicsCategory.Distance, "Sichtweite"),
        (GraphicsCategory.Effects, "Effekte"),
    ];

    private readonly Func<GameInstallation?> _game;
    private readonly Func<GraphicsSettings?> _loadGraphics;
    private readonly Func<string> _scan;
    private readonly Func<string> _browse;
    private readonly NexusService _nexus;
    private readonly Func<bool, string> _activateNewProfiles;
    private GraphicsSettings _settings = null!;
    private int _graphicsPages;
    private bool _changed;

    // Jedes Bedienelement gleicht sich hierüber mit den aktuellen Werten ab.
    private readonly List<Action> _refreshActions = [];
    private bool _refreshing;

    /// <param name="loadGraphics">Liefert null, solange es noch keine Einstellungsdateien gibt.</param>
    /// <param name="scan">Sucht Skyrim neu und liefert eine Meldung, falls etwas nicht ging.</param>
    /// <param name="browse">Lässt den Ordner wählen, sonst wie scan.</param>
    /// <param name="activateNew">Bisheriger Stand des Schalters für neue Profile.</param>
    /// <param name="activateNewProfiles">Speichert ihn und liefert eine Meldung, falls etwas nicht ging.</param>
    public OptionsDialog(
        Func<GameInstallation?> game, Func<GraphicsSettings?> loadGraphics, Func<string> scan, Func<string> browse, NexusService nexus,
        bool activateNew, Func<bool, string> activateNewProfiles)
    {
        InitializeComponent();
        _game = game;
        _loadGraphics = loadGraphics;
        _scan = scan;
        _browse = browse;
        _nexus = nexus;
        _activateNewProfiles = activateNewProfiles;
        ActivateNewSwitch.IsChecked = activateNew;
        ActivateNewSwitch.Content = activateNew ? "Ein" : "Aus";
        ShowGraphics();
        CategoryList.SelectedIndex = 0;
        ShowGame("");
        ShowAccount();
        ShowHandler();
    }

    private void ShowGraphics()
    {
        _refreshActions.Clear();
        PresetPanel.Children.Clear();
        Pages.Children.Clear();
        CategoryList.Items.Clear();
        _changed = false;
        GraphicsSettings? settings = null;
        string? problem = null;
        try
        {
            settings = _loadGraphics();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Der Spielordner muss sich trotzdem ändern lassen.
            Log.Write($"Grafikoptionen nicht lesbar: {e}");
            problem = $"Die Grafikoptionen konnten nicht gelesen werden: {e.Message}";
        }

        if (settings is not null)
        {
            AddGraphics(settings);
        }
        else
        {
            CategoryList.Items.Add("Grafik");
            Pages.Children.Add(new TextBlock
            {
                Text = problem ?? (_game() is null
                    ? "Wähle zuerst unter „Spielordner“ dein Skyrim aus."
                    : "Skyrim hat noch keine Einstellungsdateien. Klicke auf der Startseite einmal auf „Spielen“, dann legt der Bethesda-Launcher sie an."),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        _graphicsPages = Pages.Children.Count;
        CategoryList.Items.Add("Spielordner");
        CategoryList.Items.Add("Profile");
        CategoryList.Items.Add("Nexus");
        ShowButtons();
    }

    private void AddGraphics(GraphicsSettings settings)
    {
        _settings = settings;
        AddPresets(settings.Options.Single(option => option.Category == GraphicsCategory.Preset));
        foreach (var (category, name) in Categories)
        {
            var page = new StackPanel { Visibility = Visibility.Collapsed };
            foreach (var option in settings.Options.Where(option => option.Category == category))
            {
                page.Children.Add(CreateRow(option));
            }

            Pages.Children.Add(page);
            CategoryList.Items.Add(name);
        }

        RefreshAll();
    }

    private void Category_Changed(object sender, SelectionChangedEventArgs e)
    {
        var index = CategoryList.SelectedIndex;
        for (var i = 0; i < Pages.Children.Count; i++)
        {
            Pages.Children[i].Visibility = VisibleIf(i == index);
        }

        PresetArea.Visibility = VisibleIf(index < _graphicsPages && PresetPanel.Children.Count > 0);
        GamePage.Visibility = VisibleIf(index == _graphicsPages);
        ProfilesPage.Visibility = VisibleIf(index == _graphicsPages + 1);
        NexusPage.Visibility = VisibleIf(index == _graphicsPages + 2);
        ErrorText.Text = "";
    }

    private void AddPresets(GraphicsOption option)
    {
        foreach (var choice in option.Choices)
        {
            var button = new RadioButton
            {
                Content = choice.Name,
                Style = (Style)FindResource("PresetStyle"),
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            button.Checked += (_, _) => Apply(choice);
            _refreshActions.Add(() => button.IsChecked = option.Current(_settings.Ini) == choice);
            PresetPanel.Children.Add(button);
        }

        _refreshActions.Add(() => CustomText.Visibility =
            option.Current(_settings.Ini) is null ? Visibility.Visible : Visibility.Hidden);
    }

    private DockPanel CreateRow(GraphicsOption option)
    {
        FrameworkElement control = option.IsSwitch ? CreateSwitch(option)
            : option.Choices.Count > 4 ? CreateList(option)
            : CreateStepper(option);
        control.Width = ControlWidth;

        var row = new DockPanel { MinHeight = 46 };
        DockPanel.SetDock(control, Dock.Right);
        row.Children.Add(control);
        row.Children.Add(new TextBlock
        {
            Text = option.Name,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        });
        return row;
    }

    private CheckBox CreateSwitch(GraphicsOption option)
    {
        var box = new CheckBox { Style = (Style)FindResource("SwitchStyle"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, option.Name);
        box.Checked += (_, _) => Apply(option.Choices[1]);
        box.Unchecked += (_, _) => Apply(option.Choices[0]);
        _refreshActions.Add(() =>
        {
            // Fehlt der Eintrag in der INI, ist der Zustand unbekannt.
            var current = option.Current(_settings.Ini);
            box.IsChecked = current is null ? null : current == option.Choices[1];
            box.Content = current?.Name ?? "Nicht festgelegt";
        });
        return box;
    }

    private DockPanel CreateStepper(GraphicsOption option)
    {
        var text = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var previous = CreateArrow(LeftArrow, $"{option.Name}: vorherige Stufe", Dock.Left);
        var next = CreateArrow(RightArrow, $"{option.Name}: nächste Stufe", Dock.Right);
        previous.Click += (_, _) => Apply(option.Choices[CurrentIndex() - 1]);
        next.Click += (_, _) => Apply(option.Choices[CurrentIndex() + 1]);
        _refreshActions.Add(() =>
        {
            var index = CurrentIndex();
            text.Text = index < 0 ? Custom : option.Choices[index].Name;
            previous.IsEnabled = index > 0;
            next.IsEnabled = index < option.Choices.Count - 1;
        });

        var panel = new DockPanel();
        panel.Children.Add(previous);
        panel.Children.Add(next);
        panel.Children.Add(text);
        return panel;

        // -1 bei eigenen Werten: Dann führt nur der rechte Pfeil weiter, zur ersten Stufe.
        int CurrentIndex() => option.Current(_settings.Ini) is { } current ? option.Choices.ToList().IndexOf(current) : -1;
    }

    private Button CreateArrow(Geometry shape, string name, Dock dock)
    {
        var button = new Button { Style = (Style)FindResource("ArrowStyle"), Tag = shape };
        AutomationProperties.SetName(button, name);
        DockPanel.SetDock(button, dock);
        return button;
    }

    private ComboBox CreateList(GraphicsOption option)
    {
        var box = new ComboBox { ItemsSource = option.Choices, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, option.Name);
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is GraphicsChoice choice)
            {
                Apply(choice);
            }
        };
        _refreshActions.Add(() => box.SelectedItem = option.Current(_settings.Ini));
        return box;
    }

    private void Apply(GraphicsChoice choice)
    {
        if (_refreshing)
        {
            return;
        }

        choice.Apply(_settings.Ini);
        _changed = true;
        ShowButtons();
        RefreshAll();
    }

    // Die Gesamtqualität ändert andere Optionen und umgekehrt, daher immer alle abgleichen.
    private void RefreshAll()
    {
        _refreshing = true;
        foreach (var refresh in _refreshActions)
        {
            refresh();
        }

        _refreshing = false;
    }

    private static Visibility VisibleIf(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    // Nur die Grafik wird erst beim Speichern übernommen, alles andere gilt sofort.
    private void ShowButtons()
    {
        SaveButton.Visibility = VisibleIf(_changed);
        CancelButton.Content = _changed ? "Abbrechen" : "Schließen";
    }

    private void Scan_Click(object sender, RoutedEventArgs e) => ChangeGame(_scan);

    private void Browse_Click(object sender, RoutedEventArgs e) => ChangeGame(_browse);

    private void ChangeGame(Func<string> change)
    {
        var before = _game()?.Folder;
        var message = change();
        if (_game()?.Folder != before)
        {
            ShowGraphics();
            CategoryList.SelectedIndex = _graphicsPages;
        }

        ShowGame(message);
    }

    private void ShowGame(string message)
    {
        var game = _game();
        GameText.Text = game is null ? "Noch kein Skyrim ausgewählt" : $"Skyrim {game.Version?.ToString(3)}{game.Store switch { GameStore.Steam => ", Steam", GameStore.Gog => ", GOG", _ => "" }}";
        FolderText.Text = game?.Folder ?? "";
        ErrorText.Text = message;
    }

    private async void ShowAccount()
    {
        var key = _nexus.Account.Key;
        LoginPanel.Visibility = VisibleIf(key is null);
        LogoutButton.Visibility = VisibleIf(key is not null);
        AccountText.Text = key is null ? "Nicht angemeldet." : "Angemeldet. Das Konto wird geprüft …";
        if (key is null)
        {
            return;
        }

        try
        {
            AccountText.Text = Describe(await _nexus.Client.Validate());
        }
        catch (IOException e)
        {
            AccountText.Text = e.Message;
        }
    }

    private static string Describe(NexusUser user) => user.IsPremium
        ? $"Angemeldet als {user.Name}, mit Premium. NordCore kann Dateien direkt laden."
        : $"Angemeldet als {user.Name}. Ohne Premium startest du jeden Download mit einem Klick auf der Nexus-Seite.";

    private async void Login_Click(object sender, RoutedEventArgs e)
    {
        var key = KeyBox.Password.Trim();
        ErrorText.Text = "";
        if (key.Length == 0 || key.Any(c => c is <= ' ' or > '~'))
        {
            ErrorText.Text = "Füge zuerst den Schlüssel von der Nexus-Seite ein.";
            return;
        }

        LoginButton.IsEnabled = false;
        try
        {
            await _nexus.Client.Validate(key);
            _nexus.Account.Save(key);
            KeyBox.Clear();
            ShowAccount();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            ErrorText.Text = ex.Message;
        }
        finally
        {
            LoginButton.IsEnabled = true;
        }
    }

    private void Logout_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _nexus.Account.Forget();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorText.Text = ex.Message;
        }

        ShowAccount();
    }

    private void KeyPage_Click(object sender, RoutedEventArgs e) => ErrorText.Text = WebPage.Open("https://next.nexusmods.com/settings/api-keys") ?? "";

    private void ActivateNew_Click(object sender, RoutedEventArgs e)
    {
        var activate = ActivateNewSwitch.IsChecked == true;
        ActivateNewSwitch.Content = activate ? "Ein" : "Aus";
        ErrorText.Text = _activateNewProfiles(activate);
    }

    private void ShowHandler()
    {
        var active = _nexus.Handler.IsActive;
        HandlerSwitch.IsChecked = active;
        HandlerSwitch.Content = active ? "Ein" : "Aus";
        HandlerText.Text = "Gemeint sind die Knöpfe „Mod Manager Download“ auf den Nexus-Seiten. "
            + (active ? "Beim Ausschalten bekommt das vorige Programm sie zurück."
                : _nexus.Handler.Other is { } other ? $"Bisher öffnen sie {other}. NordCore merkt sich das und kann es zurückstellen."
                : "Bisher öffnet sie kein Programm.");
    }

    private void Handler_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        try
        {
            if (HandlerSwitch.IsChecked == true)
            {
                _nexus.Handler.Activate();
            }
            else
            {
                _nexus.Handler.Deactivate();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Write($"Nexus-Knöpfe nicht umgestellt: {ex.Message}");
            ErrorText.Text = ex.Message;
        }

        ShowHandler();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (GameLauncher.IsGameRunning())
        {
            // Skyrim überschreibt die Datei beim Beenden mit seinen eigenen Werten.
            ErrorText.Text = "Skyrim läuft gerade. Beende das Spiel, bevor du die Grafikoptionen speicherst.";
            return;
        }

        try
        {
            _settings.Save();
            _changed = false;
            ShowButtons();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Grafikoptionen nicht gespeichert: {ex}");
            ErrorText.Text = $"Speichern fehlgeschlagen: {ex.Message}";
        }
    }
}
