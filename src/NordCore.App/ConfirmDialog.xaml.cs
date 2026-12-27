using System.Windows;

namespace NordCore.App;

/// <summary>Rückfrage im eigenen Design. Anders als MessageBox spielt sie keinen Windows-Ton ab.</summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string question, string detail, string action)
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        Title = title;
        QuestionText.Text = question;
        DetailText.Text = detail;
        ConfirmButton.Content = action;
        CancelButton.Focus();
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
