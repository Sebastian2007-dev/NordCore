using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Führt zum offiziellen Download und übernimmt das Archiv, sobald es im Download-Ordner liegt.</summary>
public partial class DownloadDialog : Window
{
    private readonly string _page;
    private readonly DownloadWatcher _downloads;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };

    private DownloadDialog(string title, string intro, string detail, string page, DownloadWatcher downloads)
    {
        InitializeComponent();
        _page = page;
        _downloads = downloads;
        Title = title;
        IntroText.Text = intro;
        DetailText.Text = detail;
        StatusText.Text = "NordCore wartet auf den Download und erkennt ihn von selbst.";
        _timer.Tick += async (_, _) => await Look();
        Loaded += async (_, _) => await Look();
        Closed += (_, _) => _timer.Stop();
    }

    public string? Archive { get; private set; }

    public static DownloadDialog ForSkse(Version? game) => new(
        "SKSE einrichten",
        "SKSE erweitert Skyrim, viele Mods funktionieren nur damit. NordCore darf es nicht mitliefern, deshalb lädst du es einmal selbst herunter. Alles Weitere erledigt NordCore.",
        game is null ? "" : $"Du brauchst die Ausgabe für Skyrim {game.ToString(3)}.",
        Skse.DownloadPage(game),
        new SkseDownloads(Skse.DownloadFolder, game));

    public static DownloadDialog ForAddressLibrary(Version? game) => new(
        "Address Library einrichten",
        "Die Address Library sagt vielen SKSE-Mods, wo sie in deiner Skyrim-Version etwas finden. Es gibt sie nur auf Nexus, deshalb lädst du sie einmal selbst herunter. Alles Weitere erledigt NordCore.",
        game is null ? "" : $"Lade die Datei „All in one“, in deren Namen {game.ToString(3)} steht.",
        AddressLibrary.DownloadPage,
        AddressLibrary.Downloads(Skse.DownloadFolder, game));

    public static DownloadDialog ForBodySlide() => new(
        "BodySlide einrichten",
        "BodySlide baut Körper und Kleidung in der Form, die du wählst. Das fertige Programm gibt es nur auf Nexus, deshalb lädst du es einmal selbst herunter. NordCore bedient es danach im Hintergrund.",
        "Lade die Hauptdatei „BodySlide and Outfit Studio“ und nimm nur Archive von dort. BodySlide ist ein Programm, das NordCore auf deinem PC ausführt.",
        BodySlideTool.DownloadPage,
        BodySlideTool.Downloads(Skse.DownloadFolder));

    public static DownloadDialog ForEnb() => new(
        "ENB einrichten",
        "ENB verändert Licht und Farben in Skyrim und kostet viel Grafikleistung. Der Autor verbietet die Verbreitung über Programme wie NordCore, deshalb lädst du es selbst von seiner Seite herunter. Alles Weitere erledigt NordCore.",
        "Nimm die oberste Version in der Liste. Die Seite hat keine verschlüsselte Verbindung, deshalb kann dein Browser vor dem Download warnen. Achte darauf, dass die Adresse mit enbdev.com beginnt.",
        Enb.DownloadPage,
        Enb.Downloads(Skse.DownloadFolder));

    public static DownloadDialog ForBody() => new(
        "Grundkörper fehlt",
        "Mindestens eine deiner Mods ist nur ein Aufsatz oder Kleidung für den Körper CBBE. CBBE selbst ist eine eigene Mod und bringt die Körperformen mit, aus denen du dann wählst.",
        "Lade die Hauptdatei „Caliente's Beautiful Bodies Enhancer -CBBE-“ herunter.",
        BodySlideTool.BodyPage,
        BodySlideTool.BodyDownloads(Skse.DownloadFolder));

    /// <summary>Eine Mod, die eine andere braucht. Der Name des Archivs ist unbekannt, deshalb zählt nur der Inhalt.</summary>
    public static DownloadDialog ForMissing(string needing, MissingFile missing) => new(
        "Fehlende Mod holen",
        $"„{needing}“ braucht {missing.Name}. Lade die Mod herunter, NordCore übernimmt sie dann von selbst.",
        missing.Link is null
            ? $"Die genaue Seite kennt NordCore nicht. Es öffnet die Suche auf Nexus. Gesucht wird die Mod, die {missing.File} enthält."
            : $"Gesucht wird das Archiv, das {missing.File} enthält.",
        Uri.TryCreate(missing.Link, UriKind.Absolute, out var link) && link.Scheme is "https" or "http"
            ? link.AbsoluteUri
            : $"https://www.nexusmods.com/games/skyrimspecialedition/mods?keyword={Uri.EscapeDataString(Path.GetFileNameWithoutExtension(missing.File))}",
        new DownloadWatcher(
            Skse.DownloadFolder, _ => true,
            archive => archive.Files.Any(file => $"/{file.Path}".EndsWith("/" + missing.File.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)),
            TimeSpan.FromDays(7)));

    private async Task Look()
    {
        _timer.Stop();
        var found = await Task.Run(_downloads.Find);
        if (!IsVisible)
        {
            return;
        }

        if (found is null)
        {
            _timer.Start();
        }
        else
        {
            Use(found);
        }
    }

    private void Use(string archive)
    {
        Archive = archive;
        DialogResult = true;
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(_page) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception ex)
        {
            Log.Write($"Browser nicht geöffnet: {ex.Message}");
            StatusText.Text = $"Der Browser ließ sich nicht öffnen. Die Adresse lautet: {_page}";
        }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Archiv auswählen", Filter = "Archive (*.7z;*.zip;*.rar)|*.7z;*.zip;*.rar" };
        if (dialog.ShowDialog(this) == true && IsVisible)
        {
            Use(dialog.FileName);
        }
    }
}
