using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using NordCore.Core;

namespace NordCore.App;

/// <summary>Was beim letzten Spiel aufgefallen ist. Betroffene Mods lassen sich hier gleich ausschalten.</summary>
public partial class ReportDialog : ManagerDialog
{
    public ReportDialog(ModManager manager)
        : base(manager)
    {
        InitializeComponent();
        ShowState(null);
    }

    protected override TextBlock ErrorBlock => ErrorText;

    protected override void ShowState(string? selectedId)
    {
        FindingPanel.Children.Clear();
        if (Manager.LastReport is not { } report)
        {
            ResultText.Text = "Noch kein Bericht";
            AdviceText.Visibility = Visibility.Collapsed;
            return;
        }

        ResultText.Text = report.Crashed ? "Skyrim ist abgestürzt" : report.HasProblems ? "Nicht alles lief richtig" : "Alles in Ordnung";
        TimeText.Text = $"{report.Started:dd.MM.yyyy HH:mm} bis {report.Ended:HH:mm} Uhr";
        AdviceText.Visibility = report.Crashed ? Visibility.Visible : Visibility.Collapsed;
        var mods = Manager.Mods;
        var offered = new HashSet<string>();
        foreach (var finding in report.Findings)
        {
            var row = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            // Eine Mod kann mehrfach vorkommen, ein Knopf genügt.
            if (mods.FirstOrDefault(entry => entry.Mod.Id == finding.ModId) is { } entry && offered.Add(entry.Mod.Id))
            {
                var button = new Button { Content = entry.Enabled ? "Ausschalten" : "Einschalten", VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(button, $"{entry.Mod.Name} {button.Content}");
                button.Click += (_, _) => Change(entry.Mod, () => Manager.SetEnabled(entry.Mod, !entry.Enabled));
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
            }

            row.Children.Add(new TextBlock
            {
                Text = finding.Text,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 18, 0),
                Foreground = (Brush)FindResource(finding.IsProblem ? "WarningBrush" : "IceBrush"),
            });
            FindingPanel.Children.Add(row);
        }
    }
}
