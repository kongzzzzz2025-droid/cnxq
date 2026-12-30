using System.Windows;

namespace ChinaChessAssistant;

public partial class UpdateDialog : Window
{
    public UpdateDialog(
        string title,
        string message,
        string? versionText = null,
        string? releaseNotes = null,
        string confirmText = "确定",
        string? cancelText = null,
        string iconText = "↻")
    {
        InitializeComponent();
        TitleText.Text = title;
        IconText.Text = iconText;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        CancelButton.Visibility = cancelText is null
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (cancelText is not null)
            CancelButton.Content = cancelText;
        VersionText.Visibility = string.IsNullOrWhiteSpace(versionText)
            ? Visibility.Collapsed
            : Visibility.Visible;
        VersionText.Text = versionText;
        ReleaseNotesBorder.Visibility = string.IsNullOrWhiteSpace(releaseNotes)
            ? Visibility.Collapsed
            : Visibility.Visible;
        ReleaseNotesText.Text = releaseNotes ?? string.Empty;
        CloseButton.Visibility = cancelText is null
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
