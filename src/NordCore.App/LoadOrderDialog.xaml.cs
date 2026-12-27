using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Zeigt, in welcher Reihenfolge Skyrim die Plugins lädt, was über sie bekannt ist und eigene Regeln dazu.</summary>
public partial class LoadOrderDialog : ManagerDialog
{
    // Name ist null beim Eintrag für das Spiel insgesamt.
    private readonly List<(string? Name, string Title, string Source)> _items = [];
    private string? _selected;

    public LoadOrderDialog(ModManager manager)
        : base(manager)
    {
        InitializeComponent();
        _selected = manager.Order.Notes.FirstOrDefault(note => note.IsError)?.Plugin;
        ShowState(null);
    }

    protected override TextBlock ErrorBlock => ErrorText;

    protected override void ShowState(string? selectedId)
    {
        var order = Manager.Order;
        var selected = _selected;
        _items.Clear();
        PluginList.Items.Clear();
        if (order.Notes.Any(note => note.Plugin is null))
        {
            _items.Add((null, "Skyrim", "Allgemeine Hinweise"));
        }

        var mods = Manager.Mods.Where(entry => entry.Enabled).Select(entry => entry.Mod).ToList();
        foreach (var (index, plugin) in order.Plugins.Index())
        {
            // Bei gleichnamigen Plugins gilt das der letzten Mod.
            var mod = mods.LastOrDefault(mod => mod.Plugins.Any(item => item.Name.Equals(plugin, StringComparison.OrdinalIgnoreCase)));
            _items.Add((plugin, $"{index + 1}.  {plugin}", mod?.Name ?? ""));
        }

        foreach (var (name, title, _) in _items)
        {
            var text = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 330 };
            if (NotesOf(name).Any(note => note.IsError))
            {
                text.Foreground = (Brush)FindResource("WarningBrush");
            }

            var item = new ListBoxItem { Content = text };
            AutomationProperties.SetName(item, title);
            PluginList.Items.Add(item);
        }

        RulesText.Text = order.HasRules
            ? $"Regeln des LOOT-Projekts, Stand {Manager.Rules?.Updated:dd.MM.yyyy}."
            : "Die Regeln des LOOT-Projekts fehlen noch. Bis NordCore sie laden kann, gilt eine einfache Reihenfolge.";
        PluginList.SelectedIndex = _items.Count == 0 ? -1 : Math.Max(0, _items.FindIndex(item => item.Name == selected));
        PluginList.ScrollIntoView(PluginList.SelectedItem);
    }

    private IEnumerable<LoadOrderNote> NotesOf(string? plugin) => Manager.Order.Notes.Where(note => note.Plugin == plugin);

    private void Plugin_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PluginList.SelectedIndex < 0)
        {
            return;
        }

        var (name, title, source) = _items[PluginList.SelectedIndex];
        _selected = name;
        NameText.Text = name ?? title;
        SourceText.Text = source;
        var notes = NotesOf(name).ToList();
        Show(ProblemText, notes.Where(note => note.IsError));
        Show(WarningText, notes.Where(note => !note.IsError));
        FineText.Visibility = notes.Count == 0 && Manager.Order.HasRules ? Visibility.Visible : Visibility.Collapsed;
        RulePanel.Visibility = name is null ? Visibility.Collapsed : Visibility.Visible;
        if (name is not null)
        {
            ShowRules(name);
        }
    }

    private void ShowRules(string plugin)
    {
        OwnRulePanel.Children.Clear();
        var rules = Manager.OwnRules.Where(rule => rule.Plugin == plugin).ToList();
        foreach (var rule in rules)
        {
            var button = new Button { Content = "Löschen", VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(button, $"Regel nach {rule.After} löschen");
            button.Click += (_, _) => Change(null, () => Manager.RemoveOwnRule(rule));
            DockPanel.SetDock(button, Dock.Right);
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            row.Children.Add(button);
            row.Children.Add(new TextBlock { Text = $"Lädt nach {rule.After}", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) });
            OwnRulePanel.Children.Add(row);
        }

        AfterPicker.ItemsSource = Manager.Order.Plugins.Where(other => other != plugin && rules.All(rule => rule.After != other)).ToList();
        AfterPicker.SelectedIndex = -1;
        AddButton.IsEnabled = false;
    }

    private void After_Changed(object sender, SelectionChangedEventArgs e) => AddButton.IsEnabled = AfterPicker.SelectedItem is not null;

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is { } plugin && AfterPicker.SelectedItem is string after)
        {
            Change(null, () => Manager.AddOwnRule(new OwnOrderRule(plugin, after)));
        }
    }

    private static void Show(TextBlock block, IEnumerable<LoadOrderNote> notes)
    {
        block.Text = string.Join("\n\n", notes.Select(note => note.Text));
        block.Visibility = block.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}
