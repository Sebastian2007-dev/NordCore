using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Zeigt, in welcher Reihenfolge Skyrim die Plugins lädt und was über sie bekannt ist.</summary>
public partial class LoadOrderDialog : Window
{
    // Name ist null beim Eintrag für das Spiel insgesamt.
    private readonly List<(string? Name, string Title, string Source)> _items = [];
    private readonly LoadOrder _order;

    public LoadOrderDialog(LoadOrder order, IReadOnlyList<Mod> mods, DateTime? rulesUpdated)
    {
        InitializeComponent();
        _order = order;
        if (order.Notes.Any(note => note.Plugin is null))
        {
            _items.Add((null, "Skyrim", "Allgemeine Hinweise"));
        }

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
            ? $"Regeln des LOOT-Projekts, Stand {rulesUpdated:dd.MM.yyyy}."
            : "Die Regeln des LOOT-Projekts fehlen noch. Bis NordCore sie laden kann, gilt eine einfache Reihenfolge.";
        PluginList.SelectedIndex = _items.Count == 0 ? -1 : Math.Max(0, _items.FindIndex(item => NotesOf(item.Name).Any(note => note.IsError)));
    }

    private IEnumerable<LoadOrderNote> NotesOf(string? plugin) => _order.Notes.Where(note => note.Plugin == plugin);

    private void Plugin_Changed(object sender, SelectionChangedEventArgs e)
    {
        var (name, title, source) = _items[PluginList.SelectedIndex];
        NameText.Text = name ?? title;
        SourceText.Text = source;
        var notes = NotesOf(name).ToList();
        Show(ErrorText, notes.Where(note => note.IsError));
        Show(WarningText, notes.Where(note => !note.IsError));
        FineText.Visibility = notes.Count == 0 && _order.HasRules ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void Show(TextBlock block, IEnumerable<LoadOrderNote> notes)
    {
        block.Text = string.Join("\n\n", notes.Select(note => note.Text));
        block.Visibility = block.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}
