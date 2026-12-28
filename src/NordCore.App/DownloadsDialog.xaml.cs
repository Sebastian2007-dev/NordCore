using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Downloads von Nexus: Fortschritt, Importieren und Ersetzen einer älteren Fassung.</summary>
public partial class DownloadsDialog : ManagerDialog
{
    private readonly NexusService _nexus;
    private readonly Dictionary<int, ProgressBar> _bars = [];
    private string _shown = "";
    private bool _queued;

    public DownloadsDialog(ModManager manager, NexusService nexus)
        : base(manager)
    {
        InitializeComponent();
        _nexus = nexus;
        nexus.Downloads.Changed += Downloads_Changed;
        Closed += (_, _) => nexus.Downloads.Changed -= Downloads_Changed;
        ShowState(null);
    }

    public static string ButtonText(NexusDownloads downloads) =>
        downloads.Items.Count(item => item.State is DownloadState.Waiting or DownloadState.Loading) is > 0 and var count ? $"Downloads ({count})" : "Downloads";

    protected override TextBlock ErrorBlock => ErrorText;

    // Der Fortschritt meldet sich oft, das Fenster zieht nur einmal nach.
    private void Downloads_Changed()
    {
        if (!_queued)
        {
            _queued = true;
            Dispatcher.BeginInvoke(() =>
            {
                _queued = false;
                Update();
            });
        }
    }

    protected override void ShowState(string? selectedId)
    {
        _shown = "";
        Update();
    }

    private void Update()
    {
        var items = _nexus.Downloads.Items;
        // Nur der Fortschritt: Die Zeilen bleiben stehen, damit Knöpfe beim Klicken nicht verschwinden.
        var state = string.Join("|", items.Select(item => $"{item.FileId} {item.State} {item.Name} {item.File}"));
        if (state != _shown || state.Length == 0)
        {
            _shown = state;
            _bars.Clear();
            ItemPanel.Children.Clear();
            var mods = Manager.Mods.Select(entry => (entry.Mod, Source: _nexus.Downloads.SourceOf(entry.Mod))).ToList();
            foreach (var item in items)
            {
                ItemPanel.Children.Add(CreateRow(item, mods));
            }

            EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = _nexus.Account.Key is null ? "Melde dich zuerst unter „Optionen“ bei Nexus an."
                : !_nexus.Handler.IsActive ? "Schalte unter „Optionen“ bei Nexus ein, dass NordCore die Downloads öffnet."
                : "Noch keine Downloads. Klicke bei einer Mod auf Nexus auf „Mod Manager Download“.";
        }

        foreach (var item in items)
        {
            if (_bars.TryGetValue(item.FileId, out var bar))
            {
                bar.Value = item.Progress;
            }
        }
    }

    private FrameworkElement CreateRow(NexusDownload item, IReadOnlyList<(Mod Mod, NexusSource? Source)> mods)
    {
        var imported = mods.FirstOrDefault(mod => mod.Source?.FileId == item.FileId).Mod;
        // Eine andere Datei derselben Seite ist oft die ältere Fassung. Bei mehreren hilft nur die Update-Suche weiter.
        var same = mods.Where(mod => mod.Source?.ModId == item.ModId).Select(mod => mod.Mod).ToList();
        var older = same.Find(mod => _nexus.Updates.For(mod)?.FileId == item.FileId) ?? (same.Count == 1 ? same[0] : null);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (item is { State: DownloadState.Done, File: { } file } && imported is null)
        {
            if (older is not null)
            {
                AddButton(buttons, "Ersetzen", $"„{older.Name}“ ersetzen", () => Reinstall(older, file));
            }

            AddButton(buttons, "Importieren", $"{item.Name} importieren", () => Import([file]));
        }

        if (item.State == DownloadState.Failed)
        {
            AddButton(buttons, "Seite öffnen", $"Nexus-Seite von {item.Name}", () => ErrorText.Text = WebPage.Open(NexusLink.PageOf(item.ModId, item.FileId)) ?? "");
        }

        var running = item.State is DownloadState.Waiting or DownloadState.Loading;
        AddButton(buttons, running ? "Abbrechen" : "Ausblenden", $"{item.Name} {(running ? "abbrechen" : "ausblenden")}", () => _nexus.Downloads.Remove(item));

        var texts = new StackPanel { Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = item.Version is null ? item.Name : $"{item.Name}  ·  {item.Version}", FontSize = 23, TextTrimming = TextTrimming.CharacterEllipsis });
        if (item.State == DownloadState.Loading)
        {
            var bar = new ProgressBar { Maximum = 1, Margin = new Thickness(0, 8, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(bar, item.Name);
            texts.Children.Add(bar);
            _bars[item.FileId] = bar;
        }
        else
        {
            texts.Children.Add(new TextBlock
            {
                Text = item.State switch
                {
                    DownloadState.Waiting => "Wartet …",
                    DownloadState.Failed => item.Problem ?? "Fehlgeschlagen",
                    _ when imported is not null => $"Importiert als „{imported.Name}“",
                    _ when older is not null => $"Fertig. Du hast schon „{older.Name}“{(older.Version is null ? "" : $" {older.Version}")} von derselben Seite.",
                    _ => "Fertig",
                },
                Foreground = (Brush)FindResource(item.State == DownloadState.Failed ? "WarningBrush" : "MutedBrush"),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(texts);
        return row;
    }

    internal static void AddButton(Panel panel, string text, string name, Action action)
    {
        var button = new Button { Content = text, Margin = new Thickness(panel.Children.Count == 0 ? 0 : 12, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) => action();
        panel.Children.Add(button);
    }

    private void Browse_Click(object sender, RoutedEventArgs e) => ErrorText.Text = WebPage.Open("https://www.nexusmods.com/games/skyrimspecialedition/mods") ?? "";
}
