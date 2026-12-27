using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using NordCore.Core;

namespace NordCore.App;

public partial class GraphicsDialog : Window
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

    private readonly GraphicsSettings _settings;

    // Jedes Bedienelement gleicht sich hierüber mit den aktuellen Werten ab.
    private readonly List<Action> _refreshActions = [];
    private bool _refreshing;

    public GraphicsDialog(GraphicsSettings settings)
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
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

        CategoryList.SelectedIndex = 0;
        RefreshAll();
    }

    private void Category_Changed(object sender, SelectionChangedEventArgs e)
    {
        for (var i = 0; i < Pages.Children.Count; i++)
        {
            Pages.Children[i].Visibility = i == CategoryList.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
        }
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
            FontSize = 15,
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
            FontSize = 15,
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
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Grafikoptionen nicht gespeichert: {ex}");
            ErrorText.Text = $"Speichern fehlgeschlagen: {ex.Message}";
        }
    }
}
