using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Stellt die Fragen einer Mod mit Auswahl-Installer, mit Bild und Beschreibung zu jeder Möglichkeit.</summary>
public partial class FomodDialog : Window
{
    private readonly FomodInstaller _installer;
    private readonly ModAnalysis _basis;
    private readonly Dictionary<string, BitmapImage?> _pictures = [];
    private readonly Func<ModAnalysis, string?>? _warn;
    private int _page;
    private bool _warned;

    /// <param name="warn">Ein Hinweis zur fertigen Auswahl. Er erscheint einmal, danach gilt die Auswahl trotzdem.</param>
    public FomodDialog(FomodInstaller installer, ModAnalysis basis, Func<ModAnalysis, string?>? warn = null)
    {
        _warn = warn;
        InitializeComponent();
        _installer = installer;
        _basis = basis;
        Title = installer.Name is { Length: > 0 } name ? name : basis.Name;
        ShowPage();
    }

    /// <summary>Die Mod mit den gewählten Dateien.</summary>
    public ModAnalysis? Result { get; private set; }

    private FomodStep Step => _installer.VisibleSteps[_page];

    private void ShowPage()
    {
        _installer.Enter(Step);
        StepText.Text = Step.Name;
        BackButton.IsEnabled = _page > 0;
        ErrorText.Text = "";
        Scroller.ScrollToTop();
        GroupPanel.Children.Clear();
        foreach (var group in Step.Groups)
        {
            GroupPanel.Children.Add(new TextBlock
            {
                Text = $"{group.Name}  ·  {RuleOf(group)}",
                Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, GroupPanel.Children.Count == 0 ? 0 : 14, 0, 2),
            });
            foreach (var option in group.Options)
            {
                GroupPanel.Children.Add(CreateOption(group, option));
            }
        }

        UpdateOptions();
        var options = Step.Groups.SelectMany(group => group.Options).ToList();
        if (options.Count > 0)
        {
            ShowDetails(options.Find(_installer.IsSelected) ?? options[0]);
        }
    }

    private static string RuleOf(FomodGroup group) => group.Type switch
    {
        FomodGroupType.SelectExactlyOne => "eines wählen",
        FomodGroupType.SelectAtMostOne => "höchstens eines",
        FomodGroupType.SelectAtLeastOne => "mindestens eines",
        FomodGroupType.SelectAll => "gehört dazu",
        _ => "beliebig viele",
    };

    private ToggleButton CreateOption(FomodGroup group, FomodOption option)
    {
        var button = new ToggleButton { Content = option.Name, Tag = (group, option), Style = (Style)FindResource("OptionStyle") };
        AutomationProperties.SetName(button, option.Name);
        button.Click += (_, _) =>
        {
            _installer.Toggle(group, option);
            _warned = false;
            ErrorText.Text = "";
            UpdateOptions();
            ShowDetails(option);
        };
        button.MouseEnter += (_, _) => ShowDetails(option);
        button.GotKeyboardFocus += (_, _) => ShowDetails(option);
        return button;
    }

    // Eine Auswahl kann andere Möglichkeiten sperren und weitere Seiten freischalten.
    private void UpdateOptions()
    {
        foreach (var button in GroupPanel.Children.OfType<ToggleButton>())
        {
            var (group, option) = ((FomodGroup, FomodOption))button.Tag;
            button.IsChecked = _installer.IsSelected(option);
            button.IsEnabled = _installer.TypeOf(option) != FomodOptionType.NotUsable;
        }

        var count = _installer.VisibleSteps.Count;
        PageText.Text = count > 1 ? $"Seite {_page + 1} von {count}" : "";
        NextButton.Content = _page == count - 1 ? "Fertig" : "Weiter";
    }

    private void ShowDetails(FomodOption option)
    {
        OptionText.Text = option.Name;
        DescriptionText.Text = _installer.TypeOf(option) switch
        {
            FomodOptionType.Required => $"Wird benötigt. {option.Description}",
            FomodOptionType.Recommended => $"Empfohlen. {option.Description}",
            FomodOptionType.NotUsable => $"Passt nicht zu deiner Auswahl oder deinen Mods. {option.Description}",
            _ => option.Description,
        };
        Picture.Source = LoadPicture(option.ImageFile) ?? LoadPicture(_installer.ImageFile);
        PictureButton.IsEnabled = Picture.Source is not null;
    }

    private BitmapImage? LoadPicture(string? file)
    {
        if (file is null)
        {
            return null;
        }

        if (!_pictures.TryGetValue(file, out var picture))
        {
            try
            {
                picture = new BitmapImage();
                picture.BeginInit();
                // OnLoad gibt die Datei gleich wieder frei, sonst ließe sie sich später nicht aufräumen.
                picture.CacheOption = BitmapCacheOption.OnLoad;
                picture.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                picture.UriSource = new Uri(file);
                picture.EndInit();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FormatException or ArgumentException or OverflowException)
            {
                Log.Write($"Bild der Mod nicht lesbar: {Path.GetFileName(file)}: {e.Message}");
                picture = null;
            }

            _pictures[file] = picture;
        }

        return picture;
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        _page--;
        ShowPage();
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_installer.Check(Step) is { } problem)
        {
            ErrorText.Text = problem;
            return;
        }

        if (_page < _installer.VisibleSteps.Count - 1)
        {
            _page++;
            ShowPage();
            return;
        }

        try
        {
            var result = _installer.Resolve(_basis);
            if (!_warned && _warn?.Invoke(result) is { } warning)
            {
                _warned = true;
                ErrorText.Text = $"{warning} Ändere deine Auswahl oder klicke noch einmal auf „Fertig“.";
                return;
            }

            Result = result;
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write($"Auswahl nicht übernommen: {ex}");
            ErrorText.Text = ex.Message;
        }
    }

    private void Enlarge_Click(object sender, RoutedEventArgs e)
    {
        LargePicture.Source = Picture.Source;
        LargeView.Visibility = Visibility.Visible;
        LargeView.Focus();
    }

    private void Shrink_Click(object sender, RoutedEventArgs e) => LargeView.Visibility = Visibility.Collapsed;
}
