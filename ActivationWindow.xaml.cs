using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using Application = System.Windows.Application;
using Clipboard = System.Windows.Clipboard;

namespace ChinaChessAssistant;

public partial class ActivationWindow : Window
{
    private bool requestInProgress;

    public ActivationWindow()
    {
        InitializeComponent();
        DeviceIdText.Text = ((App)Application.Current).LicenseService.DeviceId;
        Loaded += ActivationWindow_Loaded;
    }

    private async void ActivationWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = await ((App)Application.Current).LicenseService.CheckAtStartupAsync();
            if (result.IsLicensed)
            {
                OpenMainWindow();
                return;
            }

            ActivationStatusText.Text = result.Message;
            ActivateButton.IsEnabled = true;
            LicenseCodeBox.Focus();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Security.SecurityException or
                                   System.Security.Cryptography.CryptographicException or
                                   ArgumentException or InvalidOperationException or
                                   LicenseProofException)
        {
            ActivationStatusText.Text = $"读取本机授权状态失败：{ex.Message}";
            ActivateButton.IsEnabled = true;
        }
    }

    private async void Activate_Click(object sender, RoutedEventArgs e)
    {
        if (requestInProgress)
            return;

        var activationCode = LicenseCodeBox.Password.Trim();
        if (activationCode.Length == 0)
        {
            ActivationStatusText.Text = "请输入联系 QQ 393623434 获取的授权码。";
            LicenseCodeBox.Focus();
            return;
        }

        requestInProgress = true;
        ActivateButton.IsEnabled = false;
        ActivationStatusText.Text = "正在向授权服务器验证…";
        try
        {
            var result = await ((App)Application.Current).LicenseService.ActivateAsync(activationCode);
            ActivationStatusText.Text = result.Message;
            if (result.IsActivated)
            {
                LicenseCodeBox.Clear();
                OpenMainWindow();
                return;
            }

            LicenseCodeBox.SelectAll();
            LicenseCodeBox.Focus();
        }
        finally
        {
            requestInProgress = false;
            ActivateButton.IsEnabled = true;
        }
    }

    private void CopyDeviceId_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(DeviceIdText.Text);
            ActivationStatusText.Text = "本机设备码已复制。";
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
        {
            ActivationStatusText.Text = $"复制设备码失败：{ex.Message}";
        }
    }

    private void LicenseCodeBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !ActivateButton.IsEnabled)
            return;
        Activate_Click(sender, e);
        e.Handled = true;
    }

    private void OpenMainWindow()
    {
        var app = (App)Application.Current;
        var mainWindow = new MainWindow(app.LicenseService);
        app.MainWindow = mainWindow;
        mainWindow.Show();
        Close();
    }
}
