using System.Windows;
using NordCore.Core;

namespace NordCore.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Title = AppInfo.Name;
        VersionText.Text = $"Version {AppInfo.Version}";
    }
}
