using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Teilt die Mods eines Profils mit anderen und legt aus einer fremden Liste ein Profil an.</summary>
public partial class ModListDialog : ManagerDialog
{
    private const string FileFilter = $"Mod-Liste von NordCore (*{SharedList.FileType})|*{SharedList.FileType}";

    private readonly NexusService _nexus;
    private SharedList? _list;

    public ModListDialog(ModManager manager, NexusService nexus)
        : base(manager)
    {
        InitializeComponent();
        _nexus = nexus;
        nexus.Downloads.Changed += Downloads_Changed;
        Closed += (_, _) => nexus.Downloads.Changed -= Downloads_Changed;
        ShowState(null);
    }

    protected override TextBlock ErrorBlock => ErrorText;

    private string _downloads = "";

    // Beim Laden ändert sich ständig der Fortschritt, hier zählt nur, ob etwas fertig ist.
    private void Downloads_Changed() => Dispatcher.BeginInvoke(() =>
    {
        if (StateOfDownloads() != _downloads)
        {
            ShowState(null);
        }
    });

    private string StateOfDownloads() => string.Join("|", _nexus.Downloads.Items.Select(item => $"{item.FileId} {item.State}"));

    protected override void ShowState(string? selectedId)
    {
        _downloads = StateOfDownloads();
        ListArea.Visibility = CreateButton.Visibility = _list is null ? Visibility.Collapsed : Visibility.Visible;
        ItemPanel.Children.Clear();
        if (_list is not { } list)
        {
            return;
        }

        var mods = Manager.Mods.Select(entry => entry.Mod).ToList();
        var missing = 0;
        foreach (var shared in list.Mods)
        {
            var own = shared.FindIn(mods, _nexus.Downloads.SourceOf);
            missing += own is null ? 1 : 0;
            ItemPanel.Children.Add(CreateRow(shared, own));
        }

        ListText.Text = list.Name;
        CountText.Text = (missing == 0 ? $"Alle {list.Mods.Count} Mods sind da." : $"{list.Mods.Count - missing} von {list.Mods.Count} Mods sind da.")
            + (list.GameVersion is { } version && version != Manager.GameVersion?.ToString(3) ? $" Die Liste stammt von Skyrim {version}, du hast {Manager.GameVersion?.ToString(3) ?? "eine unbekannte Version"}." : "");
    }

    private DockPanel CreateRow(SharedMod shared, Mod? own)
    {
        var row = new DockPanel { MinHeight = 44 };
        var state = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (own is not null)
        {
            state.Children.Add(new TextBlock
            {
                Text = shared.HasSameChoices(own) ? "Vorhanden" : "Vorhanden, andere Auswahl",
                Foreground = (Brush)FindResource("IceBrush"),
            });
        }
        else
        {
            AddGetButtons(state, shared);
        }

        DockPanel.SetDock(state, Dock.Right);
        row.Children.Add(state);
        row.Children.Add(new TextBlock
        {
            Text = shared.Version is null ? shared.Name : $"{shared.Name}  ·  {shared.Version}",
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = own is null ? 0.6 : 1,
            Margin = new Thickness(0, 0, 20, 0),
        });
        return row;
    }

    private void AddGetButtons(StackPanel state, SharedMod shared)
    {
        var download = _nexus.Downloads.Items.FirstOrDefault(item => shared.NexusFile is { } id ? item.FileId == id : item.ModId == shared.NexusMod);
        if (download is { State: DownloadState.Waiting or DownloadState.Loading })
        {
            state.Children.Add(new TextBlock { Text = "Wird geladen …", Foreground = (Brush)FindResource("MutedBrush") });
            return;
        }

        if (download is { State: DownloadState.Done, File: { } file })
        {
            DownloadsDialog.AddButton(state, "Importieren", $"{shared.Name} importieren", () => Import([file], shared.Choices));
            return;
        }

        DownloadsDialog.AddButton(state, "Archiv auswählen", $"Archiv von {shared.Name} auswählen", () =>
        {
            var dialog = new OpenFileDialog { Title = $"Archiv von „{shared.Name}“ auswählen", Filter = ArchiveFilter };
            if (dialog.ShowDialog(this) == true)
            {
                Import([dialog.FileName], shared.Choices);
            }
        });
        if (shared is { NexusMod: { } mod })
        {
            DownloadsDialog.AddButton(state, "Holen", $"{shared.Name} holen", async () =>
            {
                ErrorText.Text = "";
                ErrorText.Text = shared.NexusFile is { } id ? await NexusFetch.Start(_nexus, mod, id) : WebPage.Open(NexusLink.PageOf(mod)) ?? $"Gesucht ist die Datei „{shared.ArchiveName}“.";
            });
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        var name = string.Concat(Manager.ProfileName.Split(Path.GetInvalidFileNameChars()));
        var dialog = new SaveFileDialog { Title = "Mod-Liste speichern", Filter = FileFilter, FileName = name + SharedList.FileType };
        if (dialog.ShowDialog(this) == true)
        {
            Try(() =>
            {
                var list = Manager.Export(_nexus.Downloads.SourceOf);
                list.Save(dialog.FileName);
                ErrorText.Text = $"Gespeichert: {list.Mods.Count} Mods aus „{list.Name}“.";
            });
        }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        var dialog = new OpenFileDialog { Title = "Mod-Liste öffnen", Filter = FileFilter };
        if (dialog.ShowDialog(this) == true)
        {
            Try(() => Show(SharedList.Load(dialog.FileName)));
        }
    }

    internal void Show(SharedList list)
    {
        _list = list;
        ShowState(null);
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        var list = _list!;
        var name = list.Name.Trim();
        name = name.Length > ProfileStore.MaxNameLength ? name[..ProfileStore.MaxNameLength] : name;
        var dialog = new NameDialog("Neues Profil", name, Manager.CheckProfileName) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        IReadOnlyList<string> off = [];
        Change(null, () => off = Manager.CreateProfile(dialog.EnteredName, list, _nexus.Downloads.SourceOf), () =>
            ErrorText.Text = $"Profil „{Manager.ProfileName}“ ist angelegt und aktiv."
                + (off.Count == 0 ? "" : $" Aus blieben, weil ihnen etwas fehlt: {string.Join(", ", off)}."));
    }
}
