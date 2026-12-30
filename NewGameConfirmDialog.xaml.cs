using System.Windows;

namespace ChinaChessAssistant;

public partial class NewGameConfirmDialog : Window
{
    public NewGameConfirmDialog()
    {
        InitializeComponent();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
