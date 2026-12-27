using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Auswahl der Körperform. DialogResult ist true, wenn Choice gelten soll; null setzt zurück.</summary>
public partial class BodyDialog : Window
{
    private readonly BodyCatalog _catalog;
    private readonly BodyChoice? _current;
    private readonly Dictionary<string, ComboBox> _pickers = [];

    public BodyDialog(BodyCatalog catalog, BodyChoice? current)
    {
        InitializeComponent();
        _catalog = catalog;
        _current = current;
        foreach (var preset in catalog.Presets)
        {
            var item = new ListBoxItem { Content = new TextBlock { Text = preset.Name, TextTrimming = TextTrimming.CharacterEllipsis } };
            AutomationProperties.SetName(item, preset.Name);
            PresetList.Items.Add(item);
        }

        ResetButton.Visibility = current is null ? Visibility.Collapsed : Visibility.Visible;
        PhysicsSwitch.IsChecked = current?.Physics == true;
        UseButton.IsEnabled = catalog.Presets.Count > 0;
        VariantText.Visibility = Visibility.Collapsed;
        PresetList.SelectedIndex = Math.Max(
            catalog.Presets.ToList().FindIndex(preset => preset.Name == current?.Preset), catalog.Presets.Count == 0 ? -1 : 0);
    }

    public BodyChoice? Choice { get; private set; }

    private void Physics_Click(object sender, RoutedEventArgs e) => ShowPreset();

    private void Preset_Changed(object sender, SelectionChangedEventArgs e) => ShowPreset();

    private void ShowPreset()
    {
        if (PresetList.SelectedIndex < 0)
        {
            return;
        }

        // Beim Blättern durch die Formen bleibt die gewählte Ausführung erhalten.
        var chosen = Variants();
        var preset = _catalog.Presets[PresetList.SelectedIndex];
        NameText.Text = preset.Name;
        PhysicsSwitch.Content = PhysicsSwitch.IsChecked == true ? "Ein" : "Aus";
        PhysicsPanel.Visibility = _catalog.HasPhysics(preset) ? Visibility.Visible : Visibility.Collapsed;
        VariantPanel.Children.Clear();
        _pickers.Clear();
        foreach (var variant in _catalog.VariantsOf(preset, PhysicsSwitch.IsChecked == true))
        {
            var label = LabelOf(variant.Output);
            VariantPanel.Children.Add(new TextBlock { Text = label, Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 14, 0, 4) });
            var picker = new ComboBox { ItemsSource = variant.Outfits, HorizontalAlignment = HorizontalAlignment.Left, Width = 380 };
            AutomationProperties.SetName(picker, label);
            var wanted = chosen.GetValueOrDefault(variant.Output) ?? _current?.Variants.GetValueOrDefault(variant.Output);
            picker.SelectedIndex = Math.Max(0, variant.Outfits.ToList().IndexOf(wanted ?? ""));
            VariantPanel.Children.Add(picker);
            _pickers[variant.Output] = picker;
        }

        VariantText.Visibility = _pickers.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private Dictionary<string, string> Variants() => _pickers.ToDictionary(pair => pair.Key, pair => (string)pair.Value.SelectedItem);

    private static string LabelOf(string output) => output[(output.LastIndexOf('\\') + 1)..] switch
    {
        var name when name.Equals("femalebody", StringComparison.OrdinalIgnoreCase) => "Körper",
        var name when name.Equals("malebody", StringComparison.OrdinalIgnoreCase) => "Körper (männlich)",
        var name when name.Equals("femalehands", StringComparison.OrdinalIgnoreCase) => "Hände",
        var name when name.Equals("femalefeet", StringComparison.OrdinalIgnoreCase) => "Füße",
        var name => name,
    };

    private void Use_Click(object sender, RoutedEventArgs e)
    {
        Choice = new BodyChoice(_catalog.Presets[PresetList.SelectedIndex].Name, Variants(), PhysicsSwitch.IsChecked == true);
        DialogResult = true;
    }

    private void Reset_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
