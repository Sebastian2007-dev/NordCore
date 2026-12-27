using System.Windows;
using NordCore.Core;

namespace NordCore.App;

public partial class StoreDialog : Window
{
    public StoreDialog()
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
    }

    public GameStore SelectedStore { get; private set; }

    private void Steam_Click(object sender, RoutedEventArgs e) => Choose(GameStore.Steam);

    private void Gog_Click(object sender, RoutedEventArgs e) => Choose(GameStore.Gog);

    private void Choose(GameStore store)
    {
        SelectedStore = store;
        DialogResult = true;
    }
}
