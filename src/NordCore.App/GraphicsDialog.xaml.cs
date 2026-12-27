using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using NordCore.Core;

namespace NordCore.App;

public partial class GraphicsDialog : Window
{
    private const string Custom = "Eigene Einstellung";

    private readonly GraphicsSettings _settings;
    private readonly List<(GraphicsOption Option, ComboBox Box)> _rows = [];
    private bool _refreshing;

    public GraphicsDialog(GraphicsSettings settings)
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        _settings = settings;
        foreach (var option in settings.Options)
        {
            AddRow(option);
        }

        RefreshSelection();
    }

    private void AddRow(GraphicsOption option)
    {
        var box = new ComboBox { Width = 220 };
        AutomationProperties.SetName(box, option.Name);
        box.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && box.SelectedItem is GraphicsChoice choice)
            {
                choice.Apply(_settings.Ini);
                RefreshSelection();
            }
        };
        _rows.Add((option, box));

        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(box, Dock.Right);
        row.Children.Add(box);
        row.Children.Add(new TextBlock { Text = option.Name, VerticalAlignment = VerticalAlignment.Center });
        OptionsPanel.Children.Add(row);
    }

    // Die Gesamtqualität ändert andere Optionen und umgekehrt, daher immer alle abgleichen.
    private void RefreshSelection()
    {
        _refreshing = true;
        foreach (var (option, box) in _rows)
        {
            var current = option.Current(_settings.Ini);
            var custom = new GraphicsChoice(Custom, new Dictionary<IniKey, string>());
            box.ItemsSource = current is null ? option.Choices.Prepend(custom).ToList() : option.Choices;
            box.SelectedItem = current ?? custom;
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
