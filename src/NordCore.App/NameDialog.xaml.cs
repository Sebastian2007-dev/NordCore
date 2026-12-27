using System.Windows;

namespace NordCore.App;

public partial class NameDialog : Window
{
    private readonly Func<string, string?> _check;

    /// <param name="check">Liefert eine Fehlermeldung oder null, wenn der Name passt.</param>
    public NameDialog(string title, string name, Func<string, string?> check)
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        Title = title;
        _check = check;
        NameBox.Text = name;
        NameBox.SelectAll();
        NameBox.Focus();
    }

    public string EnteredName => NameBox.Text;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = _check(NameBox.Text) ?? "";
        if (ErrorText.Text.Length == 0)
        {
            DialogResult = true;
        }
    }
}
