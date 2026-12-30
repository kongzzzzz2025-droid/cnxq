using System.Runtime.InteropServices;
using System.Windows;
using Clipboard = System.Windows.Clipboard;

namespace ChinaChessAssistant;

public partial class DeviceCodeDialog : Window
{
    public DeviceCodeDialog(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        InitializeComponent();
        DeviceCodeText.Text = deviceId;
    }

    private void CopyDeviceCode_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(DeviceCodeText.Text);
            CopyStatusText.Text = "设备码已复制。";
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
        {
            CopyStatusText.Text = $"复制失败：{ex.Message}";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
