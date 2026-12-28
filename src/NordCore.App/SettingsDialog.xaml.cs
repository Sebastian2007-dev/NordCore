using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Die Einstellungen einer .skmod. DialogResult ist true, wenn Values gelten soll.</summary>
public partial class SettingsDialog : Window
{
    private const double ControlWidth = 280;
    private static readonly Geometry LeftArrow = Geometry.Parse("M8,0 L8,12 L0,6 Z");
    private static readonly Geometry RightArrow = Geometry.Parse("M0,0 L0,12 L8,6 Z");

    // Get liefert null, solange dort etwas Unpassendes steht.
    private sealed record Field(ModSetting Setting, Func<object?> Get, Action<object> Set);

    private readonly List<Field> _fields = [];

    public SettingsDialog(string modName, IReadOnlyList<ModSetting> settings, IReadOnlyDictionary<string, object> values)
    {
        InitializeComponent();
        NameText.Text = modName;
        foreach (var setting in settings)
        {
            var (control, field) = Create(setting);
            field.Set(values[setting.Id]);
            _fields.Add(field);
            AddRow(setting, control);
        }
    }

    public IReadOnlyDictionary<string, object> Values { get; private set; } = new Dictionary<string, object>();

    private void AddRow(ModSetting setting, FrameworkElement control)
    {
        control.Width = ControlWidth;
        control.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel { MinHeight = 46, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(control, Dock.Right);
        row.Children.Add(control);
        row.Children.Add(new TextBlock { Text = setting.Name, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) });
        Rows.Children.Add(row);
        if (setting.Hint is { Length: > 0 } hint)
        {
            Rows.Children.Add(new TextBlock
            {
                Text = hint, FontSize = 18, Foreground = (Brush)FindResource("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -6, ControlWidth + 16, 4),
            });
        }
    }

    private (FrameworkElement, Field) Create(ModSetting setting)
    {
        switch (setting.Kind)
        {
            case ModSettingKind.Switch:
                var box = new CheckBox { Style = (Style)FindResource("SwitchStyle") };
                void ShowSwitch() => box.Content = box.IsChecked == true ? "Ein" : "Aus";
                box.Click += (_, _) => ShowSwitch();
                AutomationProperties.SetName(box, setting.Name);
                return (box, new Field(setting, () => box.IsChecked == true, value =>
                {
                    box.IsChecked = (bool)value;
                    ShowSwitch();
                }));
            case ModSettingKind.Number:
                return CreateNumber(setting);
            case ModSettingKind.Choice:
            case ModSettingKind.Key:
                var isKey = setting.Kind == ModSettingKind.Key;
                var list = new ComboBox { ItemsSource = isKey ? ModKeys.All : setting.Options };
                AutomationProperties.SetName(list, setting.Name);
                return (list, new Field(setting, () => list.SelectedItem is ModKeys.Key key ? key.Name : list.SelectedItem,
                    value => list.SelectedItem = isKey ? ModKeys.Find((string)value) : value));
            default:
                var text = new TextBox { MaxLength = 1000 };
                AutomationProperties.SetName(text, setting.Name);
                return (text, new Field(setting, () => text.Text, value => text.Text = (string)value));
        }
    }

    private static string Show(double number) => number.ToString("0.######", CultureInfo.CurrentCulture);

    private (FrameworkElement, Field) CreateNumber(ModSetting setting)
    {
        var input = new TextBox { TextAlignment = TextAlignment.Center, Margin = new Thickness(8, 0, 8, 0), MaxLength = 20 };
        AutomationProperties.SetName(input, setting.Name);
        var previous = CreateArrow(LeftArrow, $"{setting.Name}: weniger", Dock.Left);
        var next = CreateArrow(RightArrow, $"{setting.Name}: mehr", Dock.Right);
        // Runden, sonst wird aus 0,1 + 0,2 eine lange Zahl.
        void Step(int direction) => input.Text = Show(Math.Round(
            Math.Clamp((setting.ParseNumber(input.Text) ?? (double)setting.Default) + direction * setting.Step, setting.Min, setting.Max), 6));
        previous.Click += (_, _) => Step(-1);
        next.Click += (_, _) => Step(1);
        input.TextChanged += (_, _) =>
        {
            var number = setting.ParseNumber(input.Text);
            previous.IsEnabled = number is null || number > setting.Min;
            next.IsEnabled = number is null || number < setting.Max;
        };
        var panel = new DockPanel();
        panel.Children.Add(previous);
        panel.Children.Add(next);
        panel.Children.Add(input);
        return (panel, new Field(setting, () => setting.ParseNumber(input.Text), value => input.Text = Show((double)value)));
    }

    private Button CreateArrow(Geometry shape, string name, Dock dock)
    {
        var button = new Button { Style = (Style)FindResource("ArrowStyle"), Tag = shape };
        AutomationProperties.SetName(button, name);
        DockPanel.SetDock(button, dock);
        return button;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_fields.Find(field => field.Setting.Accept(field.Get()) is null) is { } wrong)
        {
            ErrorText.Text = $"„{wrong.Setting.Name}“ {Expected(wrong.Setting)}";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        Values = _fields.ToDictionary(field => field.Setting.Id, field => field.Get()!);
        DialogResult = true;
    }

    private static string Expected(ModSetting setting)
    {
        if (setting.Kind != ModSettingKind.Number)
        {
            return "passt so nicht.";
        }

        var kind = setting.Whole ? "eine ganze Zahl" : "eine Zahl";
        return (setting.Min > -1e12, setting.Max < 1e12) switch
        {
            (true, true) => $"muss {kind} von {Show(setting.Min)} bis {Show(setting.Max)} sein.",
            (true, false) => $"muss {kind} ab {Show(setting.Min)} sein.",
            (false, true) => $"muss {kind} bis {Show(setting.Max)} sein.",
            _ => $"muss {kind} sein.",
        };
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        _fields.ForEach(field => field.Set(field.Setting.Default));
    }
}
