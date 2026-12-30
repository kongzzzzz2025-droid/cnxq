using System.IO;
using System.Text.Json;

namespace ChinaChessAssistant;

public partial class App : System.Windows.Application
{
    private SingleInstanceGuard? singleInstanceGuard;
    private LicenseService? licenseService;

    internal LicenseService LicenseService =>
        licenseService ?? throw new InvalidOperationException("The license service has not been initialized.");

    static App()
    {
        if (!System.Windows.Forms.Application.SetHighDpiMode(
                System.Windows.Forms.HighDpiMode.PerMonitorV2))
            throw new InvalidOperationException("Unable to enable per-monitor v2 DPI awareness.");
    }

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        singleInstanceGuard = new SingleInstanceGuard(SingleInstanceGuard.MutexName);
        if (!singleInstanceGuard.IsFirstInstance)
        {
            singleInstanceGuard.Dispose();
            singleInstanceGuard = null;
            System.Windows.MessageBox.Show(
                "象棋助手已经在运行，请切换到现有窗口。",
                "象棋助手 · XQ Sight",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            Shutdown();
            return;
        }

        AppDataInitializationResult initialization;
        try
        {
            initialization = AppDataStorage.Initialize(cleanupExpiredData: false);
            bool cleanupBeforeStartup;
            try
            {
                cleanupBeforeStartup = new EngineSettingsStore().Load().CleanupBeforeStartup;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       System.Security.SecurityException or JsonException or
                                       ArgumentException or NotSupportedException)
            {
                // MainWindow reports malformed engine settings; skip cleanup until the preference can be read.
                cleanupBeforeStartup = false;
            }

            if (cleanupBeforeStartup)
                initialization = initialization with
                {
                    Cleanup = AppDataStorage.CleanupExpiredData()
                };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Security.SecurityException or
                                   System.Security.Cryptography.CryptographicException or
                                   ArgumentException or NotSupportedException)
        {
            System.Windows.MessageBox.Show(
                $"无法初始化安装目录中的数据文件夹：\n{AppDataStorage.DataDirectory}\n\n{ex.Message}",
                "象棋助手 · XQ Sight",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        if (initialization.Cleanup.Failures.Count > 0)
        {
            var failures = string.Join(
                Environment.NewLine,
                initialization.Cleanup.Failures.Take(3));
            System.Windows.MessageBox.Show(
                $"有 {initialization.Cleanup.Failures.Count} 个过期文件无法永久删除，其他文件已照常清理。请关闭占用文件的程序后重试。\n\n{failures}",
                "清理过期数据时遇到问题",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
        }

        try
        {
            licenseService = new LicenseService();
        }
        catch (Exception ex) when (ex is InvalidOperationException or
                                   UnauthorizedAccessException or
                                   System.Security.SecurityException)
        {
            System.Windows.MessageBox.Show(
                $"无法读取本机设备标识，程序不能完成授权验证。\n\n{ex.Message}",
                "象棋助手 · XQ Sight",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        base.OnStartup(e);
    }

    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        PieceGlyphOcr.Shutdown();
        licenseService?.Dispose();
        licenseService = null;
        singleInstanceGuard?.Dispose();
        singleInstanceGuard = null;
        base.OnExit(e);
    }
}
