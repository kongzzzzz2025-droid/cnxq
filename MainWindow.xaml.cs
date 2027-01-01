using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Windows.Navigation;
using System.Runtime.InteropServices;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Brush = System.Windows.Media.Brush;
using MessageBox = System.Windows.MessageBox;
using Path = System.IO.Path;

namespace ChinaChessAssistant;

public partial class MainWindow : Window
{
    private sealed record RecommendationResult(
        ChessMove? Move,
        string? SearchScore);

    internal sealed record TrustedPositionNode(
        char[] Board, int SideToMove, long Version, ChessMove? LastMove);

    private sealed record ManualCorrectionUndoState(
        int Square,
        char PreviousPiece,
        bool WasManuallyEdited,
        char PreviousManualPiece,
        bool WasInferred,
        bool WasConflict,
        char[]? PreviousManuallyConfirmedBoard,
        int PreviousManuallyConfirmedSideToMove,
        TrustedPositionNode[] PreviousTrustedNodes,
        bool PreviousCalibrationComparisonPending,
        bool PreviousManuallyConfirmedPositionIsRuleInvalid);

    private const int TurnHotKeyId = 0x4351;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModNoRepeat = 0x4000;
    private const uint VirtualKeyF8 = 0x77;
    private const int WinProbabilitySearchMilliseconds = 2500;
    private const int MaximumTrustedPositionNodes = PositionRecordStore.MaximumHistoryNodes;
    private const int MaximumHistoryRecoveryCandidates = 8;
    private const int RequiredStableFrames = 3;
    private const int RequiredOpeningCandidateStableFrames = 2;
    private const int AutomaticRecoveryManualFallbackFrames = 25;
    private const int BasePollingIntervalMilliseconds = 250;
    private const int OpponentPollingIntervalMilliseconds = 100;
    private const int PendingPollingIntervalMilliseconds = 100;
    private const int TerminalPollingIntervalMilliseconds = 500;
    private const string ManualPieceCycle = "\0KAEHRCPkaehrcp";
    private static readonly (char Code, string Label)[] ManualPieceChoices =
    [
        ('K', "红帅"), ('A', "红仕"), ('E', "红相"), ('H', "红马"),
        ('R', "红车"), ('C', "红炮"), ('P', "红兵"),
        ('k', "黑将"), ('a', "黑士"), ('e', "黑象"), ('h', "黑马"),
        ('r', "黑车"), ('c', "黑炮"), ('p', "黑卒")
    ];

    private sealed record BoardReadResult(
        Rect? RelativeArea,
        Rect? Area,
        BitmapSource? Image,
        char[]? Board,
        int PieceCount,
        int[] UncertainSquares,
        bool[] OccupiedSquares,
        Rect? Grid,
        bool BottomSideIsBlack,
        bool SideOrientationIsReliable,
        Dictionary<int, Dictionary<char, double>> PieceScores,
        string RecognitionMode);

    private BoardVision vision;
    private readonly XiangqiEngine engine = new();
    private readonly UpdateService updateService;
    private readonly PikafishEngineSession pikafishSession = new();
    private double windowHeightBeforeSettingsExpansion;
    private bool expandedSettingsHeightApplied;
    private bool thinkingTimeSettingInitialized;
    private bool cleanupBeforeStartupSettingInitialized;
    private int thinkingTimeSeconds = EngineSettingsStore.DefaultThinkingTimeSeconds;
    private int analysisFontSize = EngineSettingsStore.DefaultAnalysisFontSize;
    private bool cleanupBeforeStartup;
    private readonly RecognitionSampleStore recognitionSampleStore;
    private readonly EngineSettingsStore engineSettingsStore;
    private readonly DispatcherTimer timer = new()
    {
        Interval = TimeSpan.FromMilliseconds(BasePollingIntervalMilliseconds)
    };
    private readonly DispatcherTimer windowStateTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly DispatcherTimer updateCheckTimer = new() { Interval = TimeSpan.FromHours(6) };
    private readonly DispatcherTimer licenseCheckTimer = new() { Interval = TimeSpan.FromHours(12) };
    private readonly HintOverlay hintOverlay = new();
    private readonly BoardScanDiagnostics boardScanDiagnostics;
    private readonly CancellationTokenSource updateCheckCancellation = new();
    private readonly PositionRecordStore positionRecordStore;
    private readonly LicenseService? licenseService;
    private readonly bool[] manualEdits = new bool[90];
    private readonly char[] manualPieces = new char[90];
    private readonly HashSet<int> inferredSquares = new();
    private readonly HashSet<int> correctionConflictSquares = new();
    private readonly List<ManualCorrectionUndoState> manualCorrectionUndoHistory = new();
    private readonly List<TrustedPositionNode> trustedPositionNodes = new();
    private char[]? renderedBoard;
    private int[] renderedMarkedSquares = Array.Empty<int>();
    private int[] renderedConflictSquares = Array.Empty<int>();
    private int? renderedSwapSelectionSquare;
    private Rect? renderedGridArea;
    private double renderedCanvasWidth;
    private double renderedCanvasHeight;
    private bool renderedBottomSideIsBlack;
    private Rect? boardArea;
    private Rect? screenGridArea;
    private Rect relativeArea;
    private IntPtr selectedWindow;
    private RegionSelectorWindow? regionSelector;
    private char[]? lastBoard;
    private char[]? recommendationFailureBoard;
    private char[]? correctionBoard;
    private char[]? pendingBoard;
    private char[]? manuallyConfirmedBoard;
    private int manuallyConfirmedSideToMove;
    private char[]? latestObservedBoard;
    private BitmapSource? latestObservedImage;
    private Rect? latestObservedGrid;
    private SavedPositionRecord? savedPosition;
    private char[]? terminalBoard;
    private int terminalSideToMove;
    private string? positionRecoveryDiagnostic;
    private string? positionRecordError;
    private string? engineSettingsWarning;
    private string? recognitionSampleWarning;
    private string? pikafishExecutablePath;
    private bool[]? latestObservedOccupancy;
    private Dictionary<int, Dictionary<char, double>> latestObservedPieceScores = new();
    private int[] latestObservedUncertainSquares = Array.Empty<int>();
    private DateTime latestObservationAt;
    private string latestRecognitionMode = "无有效识别";
    private string? rejectedOpeningCandidateSignature;
    private string? verifiedOpeningCandidateSignature;
    private char[]? verifiedOpeningCandidateBoard;
    private int verifiedOpeningCandidateSideToMove;
    private DateTime lastAutoScan;
    private DateTime lastVisibleCapture;
    private int pendingCount;
    private int newGameOpeningCandidateFrames;
    private bool newGameAwaitingPosition;
    private int? pendingNewGameOpeningMissingSquare;
    private int? inferredNewGameOpeningSquare;
    private long positionVersion;
    private bool polling;
    private long boardScanSequence;
    private DateTime boardScanStartedAt;
    private bool updateCheckInProgress;
    private bool updateDownloadInProgress;
    private bool updateDownloadCancellationRequested;
    private bool updateDownloadVerificationStarted;
    private InstallerDownloadControl? activeUpdateDownloadControl;
    private InstallerDownloadProgress? latestUpdateDownloadProgress;
    private bool updateInstallationStarted;
    private bool licenseShutdownRequested;
    private bool licenseCheckInProgress;
    private bool engineShutdownInProgress;
    private bool engineShutdownReadyToClose;
    private string? declinedUpdateVersion;
    private bool expeditePolling;
    private bool currentScanWasIncremental;
    private bool manualPaused;
    private bool minimizedPaused;
    private bool targetWindowWasForeground;
    private bool allowResync;
    private bool bottomIsBlack;
    private bool calibrationComparisonPending;
    private bool automaticRecoveryPending;
    private int automaticRecoveryUnresolvedFrames;
    private int captureVisualConfirmationFrames;
    private int recommendationFailureSideToMove;
    private bool manuallyConfirmedPositionIsRuleInvalid;
    private bool manualCorrectionActive;
    private bool resumeMonitoringAfterManualCorrection;
    private bool shortcutInteractionOwnsManualCorrection;
    private int manualCorrectionCount;
    private int? pendingSwapSquare;
    private char[]? pendingSwapBoard;
    private int? pieceReplacementSquare;
    private char[]? pieceReplacementBoard;
    private int sideToMove = 1;
    private const int OurSide = 1;
    private static bool PieceBelongsToSide(char piece, int side) =>
        piece != '\0' && char.IsUpper(piece) == (side == 1);
    private ChessMove? currentHint;
    private bool thinking;
    private bool suppressHint;
    private int analysisRevision;
    private bool turnHotKeyRegistered;
    private IntPtr windowHandle;
    private System.Windows.Interop.HwndSource? windowMessageSource;
    private CancellationTokenSource? recommendationCancellation;
    private CancellationTokenSource? winProbabilityCancellation;
    private char[]? winProbabilityBoard;
    private int winProbabilitySideToMove;
    private TrustedPositionNode? LatestTrustedPositionNode =>
        trustedPositionNodes.Count == 0 ? null : trustedPositionNodes[^1];

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr windowHandle, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr windowHandle, int id);

    public MainWindow() : this(
        new PositionRecordStore(),
        loadUserRecognitionSamples: true,
        configuredUpdateService: null,
        licenseService: null)
    {
    }

    internal MainWindow(LicenseService licenseService)
        : this(
            new PositionRecordStore(),
            loadUserRecognitionSamples: true,
            configuredUpdateService: null,
            licenseService: licenseService)
    {
    }

    private void CleanupExpiredData_Click(object sender, RoutedEventArgs e)
    {
        var confirmation = MessageBox.Show(
            this,
            $"将永久删除安装目录 Data 文件夹中超过 2 天的文件，不会移入回收站。\n\n" +
            $"目录：{AppDataStorage.DataDirectory}\n\n" +
            "引擎设置会保留；棋盘记录、识别样本、日志、更新包及其他过期文件可能被删除。是否继续？",
            "清理过期数据",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirmation != MessageBoxResult.Yes)
            return;

        AppDataCleanupResult result;
        try
        {
            result = AppDataStorage.CleanupExpiredData();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Security.SecurityException or ArgumentException or
                                   NotSupportedException)
        {
            MessageBox.Show(
                this,
                $"无法清理过期数据：{ex.Message}",
                "清理过期数据失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        boardScanDiagnostics.Write(
            "manual-data-cleanup",
            $"deletedFiles={result.DeletedFiles}; deletedBytes={result.DeletedBytes}; failures={result.Failures.Count}");

        var summary =
            $"已永久删除 {result.DeletedFiles} 个过期文件，释放 {result.DeletedBytes / (1024d * 1024d):F2} MB。";
        if (result.Failures.Count > 0)
        {
            summary += $"{Environment.NewLine}{Environment.NewLine}" +
                       $"有 {result.Failures.Count} 个文件无法删除：{Environment.NewLine}" +
                       string.Join(Environment.NewLine, result.Failures.Take(3));
        }

        MessageBox.Show(
            this,
            summary,
            "清理过期数据",
            MessageBoxButton.OK,
            result.Failures.Count == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    internal MainWindow(PositionRecordStore positionRecordStore)
        : this(
            positionRecordStore,
            loadUserRecognitionSamples: false,
            configuredUpdateService: null,
            licenseService: null)
    {
    }

    internal MainWindow(PositionRecordStore positionRecordStore, LicenseService licenseService)
        : this(
            positionRecordStore,
            loadUserRecognitionSamples: false,
            configuredUpdateService: null,
            licenseService: licenseService)
    {
    }

    internal MainWindow(PositionRecordStore positionRecordStore, UpdateService updateService)
        : this(
            positionRecordStore,
            loadUserRecognitionSamples: false,
            configuredUpdateService: updateService,
            licenseService: null)
    {
    }

    private MainWindow(
        PositionRecordStore positionRecordStore,
        bool loadUserRecognitionSamples,
        UpdateService? configuredUpdateService,
        LicenseService? licenseService)
    {
        this.positionRecordStore = positionRecordStore;
        this.licenseService = licenseService;
        this.updateService = configuredUpdateService ?? new UpdateService();
        var testDataDirectory = Path.Combine(
            AppContext.BaseDirectory,
            "test-temp",
            $"main-window-{Guid.NewGuid():N}");
        recognitionSampleStore = new RecognitionSampleStore(loadUserRecognitionSamples
            ? null
            : Path.Combine(testDataDirectory, "RecognitionSamples"));
        engineSettingsStore = new EngineSettingsStore(loadUserRecognitionSamples
            ? null
            : Path.Combine(testDataDirectory, "engine-settings.json"));
        boardScanDiagnostics = new BoardScanDiagnostics(enabled: loadUserRecognitionSamples);
        if (loadUserRecognitionSamples)
            boardScanDiagnostics.Write(
                "app-start",
                $"version={typeof(MainWindow).Assembly.GetName().Version}");
        if (loadUserRecognitionSamples)
        {
            try
            {
                var samples = recognitionSampleStore.LoadSamples(
                    out var skippedSamples, out var cleanupWarning);
                vision = new BoardVision(samples);
                if (skippedSamples > 0)
                    recognitionSampleWarning =
                        $"有 {skippedSamples} 个自定义识别样本无法读取，已忽略这些文件。";
                if (cleanupWarning is not null)
                    recognitionSampleWarning = recognitionSampleWarning is null
                        ? $"清理旧识别样本失败：{cleanupWarning}"
                        : $"{recognitionSampleWarning} 清理旧识别样本失败：{cleanupWarning}";
            }
            catch (Exception ex) when (IsRecognitionSampleException(ex))
            {
                vision = new BoardVision();
                recognitionSampleWarning = $"读取自定义识别样本失败，已回退内置模板：{ex.Message}";
            }
        }
        else
            vision = new BoardVision();

        InitializeComponent();
        if (this.licenseService is not null)
            DeviceCodeButton.Visibility = Visibility.Visible;
        InitializePieceReplacementPicker();
        UpdateCorrectionUndoButton();
        Closing += MainWindow_Closing;
        try
        {
            savedPosition = positionRecordStore.Load();
        }
        catch (Exception ex) when (IsPositionRecordException(ex))
        {
            positionRecordError = ex.Message;
        }
        try
        {
            var engineSettings = engineSettingsStore.Load(out engineSettingsWarning);
            pikafishExecutablePath = engineSettings.PikafishExecutablePath;
            thinkingTimeSeconds = engineSettings.ThinkingTimeSeconds ??
                                  EngineSettingsStore.DefaultThinkingTimeSeconds;
            analysisFontSize = engineSettings.AnalysisFontSize ??
                               EngineSettingsStore.DefaultAnalysisFontSize;
            cleanupBeforeStartup = engineSettings.CleanupBeforeStartup;
        }
        catch (Exception ex) when (IsEngineSettingsException(ex))
        {
            engineSettingsWarning = ex.Message;
            pikafishExecutablePath = EngineSettingsStore.DefaultPikafishExecutablePath;
        }
        ThinkingTimeSlider.Value = thinkingTimeSeconds;
        ApplyAnalysisFontSize(analysisFontSize);
        UpdateThinkingTimeDisplay(thinkingTimeSeconds);
        thinkingTimeSettingInitialized = true;
        StartupCleanupCheckBox.IsChecked = cleanupBeforeStartup;
        cleanupBeforeStartupSettingInitialized = true;
        UpdateEngineSelectionButtonStyles();
        timer.Tick += PollBoard;
        windowStateTimer.Tick += WatchWindowState;
        updateCheckTimer.Tick += UpdateCheckTimer_Tick;
        BoardCanvas.SizeChanged += BoardCanvas_SizeChanged;
        SourceInitialized += (_, _) =>
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            windowHandle = handle;
            ScreenTools.DisableMaximizeButton(handle);
            windowMessageSource = System.Windows.Interop.HwndSource.FromHwnd(handle)
                ?? throw new InvalidOperationException("Unable to attach the global turn shortcut.");
            windowMessageSource.AddHook(WindowMessageHook);
            turnHotKeyRegistered = RegisterHotKey(
                handle, TurnHotKeyId, ModControl | ModShift | ModNoRepeat, VirtualKeyF8);
            if (!turnHotKeyRegistered)
                SetStatus($"无法注册全局快捷键 Ctrl+Shift+F8（错误码 {Marshal.GetLastWin32Error()}）；仍可点击“到我走”。", false);
        };
        Closed += MainWindow_Closed;
        Loaded += (_, _) =>
        {
            PlaceInTopRight();
            if (this.licenseService is not null)
            {
                licenseCheckTimer.Tick += LicenseCheckTimer_Tick;
                licenseCheckTimer.Start();
                LicenseCheckTimer_Tick(this, EventArgs.Empty);
            }
            UpdateStatusText.Text = $"v{this.updateService.CurrentVersion}";
            updateCheckTimer.Start();
            _ = CheckForUpdatesAsync(showNoUpdate: false);
            if (savedPosition is not null)
            {
                CalibrationStatusText.Text = "已有上次校正";
                PieceCountText.Text = $"{PositionRecordStore.DecodeBoard(savedPosition.Board).Count(piece => piece != '\0')} 枚棋子 · 已保存校正";
                SetStatus("已加载上次保存的棋盘校正记录；选择窗口后可点击“使用上次校正”。", false);
            }
            else if (positionRecordError is not null)
                SetStatus($"读取上次校正记录失败：{positionRecordError}", false);
            if (engineSettingsWarning is not null)
                SetStatus("棋力引擎设置异常，已尝试加载默认配置。", false);
            if (pikafishExecutablePath is not null && !File.Exists(pikafishExecutablePath))
                SetStatus("Pikafish 程序文件不可用；不会自动切换内置引擎。请修复安装/引擎路径，或在设置中手动选择内置引擎。", false);
            if (recognitionSampleWarning is not null)
                SetStatus(recognitionSampleWarning, false);
        };
        RefreshWindows();
        RenderBoard();
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e) =>
        await CheckForUpdatesAsync(showNoUpdate: true);

    private async void UpdateCheckTimer_Tick(object? sender, EventArgs e) =>
        await CheckForUpdatesAsync(showNoUpdate: false);

    private async void LicenseCheckTimer_Tick(object? sender, EventArgs e)
    {
        if (licenseService is null || licenseCheckInProgress || licenseShutdownRequested)
            return;

        licenseCheckInProgress = true;
        try
        {
            var result = await licenseService.RefreshAsync();
            if (result.IsLicensed)
                return;

            licenseShutdownRequested = true;
            licenseCheckTimer.Stop();
            timer.Stop();
            windowStateTimer.Stop();
            updateCheckCancellation.Cancel();
            if (activeUpdateDownloadControl is { } downloadControl)
                _ = downloadControl.TryCancel();
            MessageBox.Show(
                this,
                result.Message,
                "设备授权已失效",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Security.SecurityException or
                                   System.Security.Cryptography.CryptographicException or
                                   InvalidOperationException)
        {
            licenseShutdownRequested = true;
            MessageBox.Show(
                this,
                $"无法安全地续验设备授权，程序即将关闭。\n\n{ex.Message}",
                "设备授权验证失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            licenseCheckTimer.Stop();
            timer.Stop();
            windowStateTimer.Stop();
            updateCheckCancellation.Cancel();
            if (activeUpdateDownloadControl is { } downloadControl)
                _ = downloadControl.TryCancel();
            Close();
        }
        finally
        {
            licenseCheckInProgress = false;
        }
    }

    private void BoardCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => RenderBoard();

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        pieceReplacementSquare = null;
        pieceReplacementBoard = null;
        PieceReplacementPopup.IsOpen = false;
        pendingSwapSquare = null;
        pendingSwapBoard = null;
        shortcutInteractionOwnsManualCorrection = false;
        manualCorrectionUndoHistory.Clear();
        timer.Stop();
        timer.Tick -= PollBoard;
        windowStateTimer.Stop();
        windowStateTimer.Tick -= WatchWindowState;
        updateCheckTimer.Stop();
        updateCheckTimer.Tick -= UpdateCheckTimer_Tick;
        licenseCheckTimer.Stop();
        licenseCheckTimer.Tick -= LicenseCheckTimer_Tick;
        BoardCanvas.SizeChanged -= BoardCanvas_SizeChanged;
        updateCheckCancellation.Cancel();
        updateCheckCancellation.Dispose();
        recommendationCancellation?.Cancel();
        winProbabilityCancellation?.Cancel();
        if (turnHotKeyRegistered)
        {
            UnregisterHotKey(windowHandle, TurnHotKeyId);
            turnHotKeyRegistered = false;
        }
        try
        {
            if (windowMessageSource is not null)
                windowMessageSource.RemoveHook(WindowMessageHook);
        }
        finally
        {
            windowMessageSource = null;
            regionSelector?.Close();
            regionSelector = null;
            hintOverlay.Clear();
            hintOverlay.Close();
        }
    }

    private void DaleiLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            if (e.Uri.Scheme != Uri.UriSchemeHttps ||
                !string.Equals(e.Uri.Host, "dalei.uk", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The website link is not an approved HTTPS address.");

            using var browserProcess =
                Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            if (browserProcess is null)
                throw new InvalidOperationException("Windows did not start a browser for dalei.uk.");
        }
        catch (Exception exception) when (
            exception is System.ComponentModel.Win32Exception or InvalidOperationException or
                System.Security.SecurityException or NotSupportedException)
        {
            MessageBox.Show(
                this,
                $"无法打开 dalei.uk：{exception.Message}",
                "打开网站失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }

        e.Handled = true;
    }

    private void DeviceCode_Click(object sender, RoutedEventArgs e)
    {
        if (licenseService is null)
        {
            SetStatus("当前窗口没有设备授权服务，无法显示设备码。", false);
            return;
        }

        var dialog = new DeviceCodeDialog(licenseService.DeviceId)
        {
            Owner = this
        };
        dialog.ShowDialog();
    }

    private async Task CheckForUpdatesAsync(bool showNoUpdate)
    {
        if (updateCheckInProgress || updateInstallationStarted)
            return;

        updateCheckInProgress = true;
        CheckUpdatesButton.IsEnabled = false;
        ResetUpdateDownloadProgress();
        UpdateStatusText.Text = "正在检查更新";
        UpdateStatusText.ToolTip = null;
        var updateDirectory = AppDataStorage.UpdatesDirectory;
        string? updateStageDirectory = null;
        InstallerDownloadControl? downloadControl = null;
        try
        {
            var manifest = await updateService.CheckForIncrementalUpdateAsync(
                updateCheckCancellation.Token);
            if (manifest is null)
            {
                UpdateStatusText.Text = $"v{updateService.CurrentVersion} · 已是最新";
                return;
            }

            if (!showNoUpdate && manifest.Version == declinedUpdateVersion)
                return;

            UpdateStatusText.Text = $"发现 v{manifest.Version}";
            var updateDialog = new UpdateDialog(
                "发现新版本",
                $"当前版本 v{updateService.CurrentVersion}",
                $"新版本 v{manifest.Version}",
                manifest.ReleaseNotes,
                "下载并安装",
                "暂不更新")
            {
                Owner = this
            };
            if (updateDialog.ShowDialog() != true)
            {
                declinedUpdateVersion = manifest.Version;
                UpdateStatusText.Text = $"v{updateService.CurrentVersion} · 暂不更新";
                return;
            }

            downloadControl = new InstallerDownloadControl();
            activeUpdateDownloadControl = downloadControl;
            updateDownloadCancellationRequested = false;
            updateDownloadVerificationStarted = false;
            latestUpdateDownloadProgress = null;
            updateDownloadInProgress = true;
            SetUpdateDownloadControls(visible: true);
            UpdateDownloadProgressBar.Visibility = Visibility.Visible;
            UpdateDownloadProgressBar.IsIndeterminate = true;
            UpdateStatusText.Text = $"正在准备 v{manifest.Version} 更新";
            UpdateStatusText.ToolTip = "仅下载本次更新清单文件；校验后由更新助手安全替换。";
            var downloadProgress = new Progress<InstallerDownloadProgress>(ShowUpdateDownloadProgress);
            updateStageDirectory = Path.Combine(updateDirectory, "staging", Guid.NewGuid().ToString("N"));
            var installDirectory = Path.GetFullPath(AppContext.BaseDirectory);
            await updateService.DownloadChangedFilesAsync(
                manifest,
                installDirectory,
                updateStageDirectory,
                updateCheckCancellation.Token,
                downloadProgress,
                downloadControl);
            var stagedManifestPath = Path.Combine(updateStageDirectory, "release-manifest.json");
            await File.WriteAllTextAsync(
                stagedManifestPath,
                JsonSerializer.Serialize(manifest),
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                updateCheckCancellation.Token);
            UpdateDownloadProgressBar.IsIndeterminate = false;
            UpdateDownloadProgressBar.Value = 100;
            UpdateStatusText.Text = $"v{manifest.Version} · 校验完成，正在启动更新助手";

            var updaterPath = Path.Combine(installDirectory, "ChinaChessUpdater.exe");
            var startInfo = new ProcessStartInfo
            {
                FileName = updaterPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = installDirectory
            };
            startInfo.ArgumentList.Add("--apply");
            startInfo.ArgumentList.Add(Environment.ProcessId.ToString(
                System.Globalization.CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add(installDirectory);
            startInfo.ArgumentList.Add(updateStageDirectory);
            startInfo.ArgumentList.Add(AppDataStorage.InstalledReleaseManifestPath);
            using var updaterProcess = Process.Start(startInfo);
            if (updaterProcess is null)
                throw new InvalidOperationException("Windows did not start the verified update helper.");

            updateInstallationStarted = true;
            updateDownloadInProgress = false;
            SetUpdateDownloadControls(visible: false);
            timer.Stop();
            windowStateTimer.Stop();
            Topmost = false;
            hintOverlay.SetTopmost(false);
            IsEnabled = false;
            UpdateStatusText.Text = "更新助手已启动，主程序正在关闭";
            Close();
        }
        catch (OperationCanceledException) when (
            downloadControl?.IsCancellationRequested == true)
        {
            UpdateStatusText.Text = "更新下载已取消";
            UpdateStatusText.ToolTip = "未完成的安装包已删除；可稍后重新检查更新。";
        }
        catch (OperationCanceledException) when (updateCheckCancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (
            exception is HttpRequestException or TaskCanceledException or IOException or
                InvalidDataException or JsonException or UnauthorizedAccessException or
                System.ComponentModel.Win32Exception or InvalidOperationException or
                FormatException or System.Security.SecurityException or NotSupportedException or
                AggregateException or TimeoutException)
        {
            var updateReady = updateStageDirectory is not null &&
                Directory.Exists(updateStageDirectory);
            var fullInstallerRequired = exception is InvalidDataException &&
                exception.Message.Contains("请先安装对应的完整安装包", StringComparison.Ordinal);
            UpdateStatusText.Text = updateReady
                ? "更新助手未启动 · 已校验的增量文件已保留"
                : fullInstallerRequired ? "需要完整安装包" : "更新检查失败";
            UpdateStatusText.ToolTip = updateReady
                ? $"暂存目录：{updateStageDirectory}{Environment.NewLine}{exception.Message}"
                : exception.Message;
            if (showNoUpdate || updateReady || fullInstallerRequired)
            {
                var errorDialog = new UpdateDialog(
                    updateReady
                        ? "更新助手未启动"
                        : fullInstallerRequired ? "需要完整安装包" : "更新检查失败",
                    updateReady
                        ? "已下载并校验增量文件，但 Windows 未能启动更新助手。暂存文件已保留；关闭此窗口后可检查更新并重试。"
                        : fullInstallerRequired
                            ? "此增量包不适用于当前版本。请先安装对应的完整安装包，再继续更新。"
                            : "无法检查或安装更新。",
                    releaseNotes: UpdateStatusText.ToolTip as string,
                    confirmText: "知道了");
                errorDialog.Owner = this;
                errorDialog.ShowDialog();
            }
        }

        finally
        {
            updateCheckInProgress = false;
            updateDownloadInProgress = false;
            if (ReferenceEquals(activeUpdateDownloadControl, downloadControl))
                activeUpdateDownloadControl = null;
            downloadControl?.Dispose();
            ResetUpdateDownloadProgress();
            if (!updateInstallationStarted)
                CheckUpdatesButton.IsEnabled = true;
        }
    }

    private void ShowUpdateDownloadProgress(InstallerDownloadProgress progress)
    {
        if (!updateDownloadInProgress)
            return;

        latestUpdateDownloadProgress = progress;
        UpdateDownloadProgressBar.Visibility = Visibility.Visible;
        if (progress.IsVerifying || activeUpdateDownloadControl?.IsVerifying == true)
        {
            updateDownloadVerificationStarted = true;
            UpdateDownloadProgressBar.IsIndeterminate = false;
            UpdateDownloadProgressBar.Value = 100;
            UpdateStatusText.Text = "下载完成，正在校验；通过后自动安装";
            UpdateStatusText.ToolTip = "安装包下载已完成，校验期间不能取消；校验通过后将立即安装。";
            SetUpdateDownloadControls(visible: true);
            return;
        }

        if (progress.TotalBytes is > 0)
        {
            var totalBytes = progress.TotalBytes.Value;
            var percentage = Math.Clamp(progress.BytesReceived * 100d / totalBytes, 0, 100);
            UpdateDownloadProgressBar.IsIndeterminate = false;
            UpdateDownloadProgressBar.Value = percentage;
            UpdateStatusText.Text = updateDownloadCancellationRequested
                ? "正在取消下载…"
                : activeUpdateDownloadControl?.IsPaused == true
                    ? $"下载已暂停 · {percentage:0}%"
                    : $"下载 {percentage:0}% · {FormatUpdateSpeed(progress.BytesPerSecond)}";
            UpdateStatusText.ToolTip =
                $"{FormatUpdateBytes(progress.BytesReceived)} / {FormatUpdateBytes(totalBytes)}" +
                $"{Environment.NewLine}速度：{FormatUpdateSpeed(progress.BytesPerSecond)}";
        }
        else
        {
            UpdateDownloadProgressBar.IsIndeterminate = true;
            UpdateStatusText.Text = updateDownloadCancellationRequested
                ? "正在取消下载…"
                : activeUpdateDownloadControl?.IsPaused == true
                    ? "下载已暂停"
                    : $"正在下载 · {FormatUpdateSpeed(progress.BytesPerSecond)}";
            UpdateStatusText.ToolTip =
                $"已接收 {FormatUpdateBytes(progress.BytesReceived)}" +
                $"{Environment.NewLine}速度：{FormatUpdateSpeed(progress.BytesPerSecond)}";
        }
        SetUpdateDownloadControls(visible: true);
    }

    private void PauseUpdateDownload_Click(object sender, RoutedEventArgs e)
    {
        var control = activeUpdateDownloadControl;
        if (!updateDownloadInProgress || control is null)
            return;

        if (control.IsPaused)
            control.Resume();
        else if (!control.Pause())
            return;

        if (latestUpdateDownloadProgress is { } progress)
            ShowUpdateDownloadProgress(progress);
        else
        {
            SetUpdateDownloadControls(visible: true);
            UpdateStatusText.Text = control.IsPaused
                ? "下载已暂停"
                : "正在连接下载服务器…";
        }
    }

    private void CancelUpdateDownload_Click(object sender, RoutedEventArgs e)
    {
        var control = activeUpdateDownloadControl;
        if (!updateDownloadInProgress || control is null)
            return;

        if (!control.TryCancel())
        {
            if (control.IsVerifying)
            {
                updateDownloadVerificationStarted = true;
                if (latestUpdateDownloadProgress is { } progress)
                    ShowUpdateDownloadProgress(progress);
            }
            return;
        }

        updateDownloadCancellationRequested = true;
        SetUpdateDownloadControls(visible: true);
        UpdateStatusText.Text = "正在取消下载并清理临时文件…";
        UpdateStatusText.ToolTip = "取消完成前仍会阻止退出，确保未完成的安装包被清理。";
    }

    private void SetUpdateDownloadControls(bool visible)
    {
        var control = activeUpdateDownloadControl;
        var canControlDownload = visible &&
            !updateDownloadVerificationStarted &&
            !updateDownloadCancellationRequested &&
            control is not null &&
            !control.IsVerifying &&
            !control.IsCancellationRequested;

        PauseUpdateDownloadButton.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        CancelUpdateDownloadButton.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        PauseUpdateDownloadButton.IsEnabled = canControlDownload;
        CancelUpdateDownloadButton.IsEnabled = canControlDownload;
        PauseUpdateDownloadButton.Content = control?.IsPaused == true ? "▶ 继续" : "Ⅱ 暂停";
    }

    private void ResetUpdateDownloadProgress()
    {
        updateDownloadInProgress = false;
        updateDownloadCancellationRequested = false;
        updateDownloadVerificationStarted = false;
        latestUpdateDownloadProgress = null;
        UpdateDownloadProgressBar.IsIndeterminate = false;
        UpdateDownloadProgressBar.Value = 0;
        UpdateDownloadProgressBar.Visibility = Visibility.Collapsed;
        SetUpdateDownloadControls(visible: false);
    }

    private static string FormatUpdateBytes(long bytes) =>
        $"{bytes / (1024d * 1024):0.0} MB";

    private static string FormatUpdateSpeed(long bytesPerSecond) =>
        bytesPerSecond <= 0
            ? "测速中"
            : bytesPerSecond >= 1024 * 1024
                ? $"{bytesPerSecond / (1024d * 1024):0.0} MB/s"
                : $"{bytesPerSecond / 1024d:0.0} KB/s";

    private async void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (engineShutdownReadyToClose)
            return;

        if (updateDownloadInProgress && !licenseShutdownRequested)
        {
            e.Cancel = true;
            UpdateStatusText.Text = "更新包正在下载或校验，完成并启动安装前不能退出";
            return;
        }

        if (!licenseShutdownRequested && !updateInstallationStarted && IsVisible)
        {
            var dialog = new UpdateDialog(
                "确认退出",
                "关闭后将停止棋盘监控与局面分析。确定要退出助手吗？",
                confirmText: "退出助手",
                cancelText: "继续使用",
                iconText: "×")
            {
                Owner = this
            };
            if (dialog.ShowDialog() != true)
            {
                e.Cancel = true;
                return;
            }
            updateCheckCancellation.Cancel();
        }

        e.Cancel = true;
        if (engineShutdownInProgress)
            return;

        engineShutdownInProgress = true;
        recommendationCancellation?.Cancel();
        winProbabilityCancellation?.Cancel();
        try
        {
            await pikafishSession.DisposeAsync();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(
                this,
                $"无法正常停止棋力引擎，退出后引擎进程可能仍会运行。{Environment.NewLine}{ex.Message}",
                "引擎关闭警告",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        engineShutdownReadyToClose = true;
        await Dispatcher.InvokeAsync(Close);
    }

    private void RefreshWindows_Click(object sender, RoutedEventArgs e) => RefreshWindows();

    private void RefreshWindows()
    {
        var oldHandle = selectedWindow;
        var windows = ScreenTools.FindWindows();
        WindowPicker.ItemsSource = windows;
        var index = windows.FindIndex(window => window.Handle == oldHandle);
        if (index >= 0)
            WindowPicker.SelectedIndex = index;
        else if (oldHandle != IntPtr.Zero)
        {
            InvalidateAnalysis();
            selectedWindow = IntPtr.Zero;
            boardArea = null;
            screenGridArea = null;
            lastBoard = null;
            ClearManualConfirmation();
            ClearLatestObservation();
            correctionBoard = null;
            allowResync = false;
            currentHint = null;
            inferredSquares.Clear();
            timer.Stop();
            windowStateTimer.Stop();
            manualPaused = false;
            minimizedPaused = false;
            hintOverlay.Clear();
            if (FindUniqueChineseChessWindow(windows) is { } replacement)
                WindowPicker.SelectedItem = replacement;
            else
                SetStatus("目标窗口已关闭，请重新选择。", false);
        }
        else if (FindUniqueChineseChessWindow(windows) is { } likelyGame)
            WindowPicker.SelectedItem = likelyGame;
        else if (windows.Count == 0)
            SetStatus("没有找到可用窗口。请先打开棋局，再刷新窗口列表。", false);
    }

    internal static GameWindowEntry? FindUniqueChineseChessWindow(
        IEnumerable<GameWindowEntry> windows)
    {
        GameWindowEntry? match = null;
        foreach (var window in windows)
        {
            if (!window.Title.Contains("象棋", StringComparison.OrdinalIgnoreCase))
                continue;
            if (match is not null)
                return null;
            match = window;
        }
        return match;
    }

    private void WindowPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        WindowPicker.IsDropDownOpen = false;
        if (WindowPicker.SelectedItem is not GameWindowEntry window || window.Handle == selectedWindow)
            return;

        InvalidateAnalysis();
        selectedWindow = window.Handle;
        var awaitingNewGamePosition = newGameAwaitingPosition;
        ResetGameTrackingState(clearBoardRegion: true);
        newGameAwaitingPosition = awaitingNewGamePosition;
        if (awaitingNewGamePosition)
            sideToMove = 0;
        MoveText.Text = "扫描中…";
        PieceCountText.Text = "正在读取窗口";
        lastAutoScan = DateTime.MinValue;
        timer.Start();
        windowStateTimer.Start();
        SetStatus($"已连接「{window.Title}」，正在自动扫描棋盘…", true);
    }

    private void SelectRegion_Click(object sender, RoutedEventArgs e)
    {
        if (WindowPicker.SelectedItem is not GameWindowEntry window)
        {
            SetStatus("请先在顶部选择游戏窗口。", false);
            return;
        }

        var clientBounds = ScreenTools.GetClientBounds(window.Handle);
        if (clientBounds is null)
        {
            SetStatus("无法读取窗口客户区，请刷新窗口列表后重试。", false);
            return;
        }

        regionSelector?.Close();
        var selector = regionSelector = new RegionSelectorWindow(
            clientBounds.Value, ScreenTools.GetDpiScale(window.Handle)) { Owner = this };
        selector.Closed += (_, _) =>
        {
            if (ReferenceEquals(regionSelector, selector))
                regionSelector = null;
        };
        selector.SelectionFinished += selected =>
        {
            if (selected is not Rect area)
            {
                SetStatus("框选已取消或范围过小，请重新框选棋盘。", timer.IsEnabled);
                return;
            }
            if (ScreenTools.GetClientBounds(window.Handle) != clientBounds)
            {
                SetStatus("框选期间游戏窗口客户区已移动或缩放，请重新框选。", timer.IsEnabled);
                return;
            }
            SetBoardArea(area, clientBounds.Value);
            StartMonitoringAfterRegionSelection();
        };
        selector.Show();
        SetStatus("在游戏画面拖动鼠标框出棋盘；框选层不会切走游戏焦点。", true);
    }

    private void StartMonitoringAfterRegionSelection()
    {
        manualPaused = false;
        minimizedPaused = false;
        timer.Start();
        SetStatus("棋盘区域已锁定，正在识别局面…", true);
    }

    private void SelectPikafishEngine_Click(object sender, RoutedEventArgs e)
    {
        SelectPikafishEngine();
    }

    private bool SelectPikafishEngine()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择官方 Pikafish 引擎程序（pikafish.exe）",
            Filter = "Pikafish 程序 (*.exe)|*.exe|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            InitialDirectory = EngineSettingsStore.DefaultPikafishDirectory,
            FileName = "pikafish.exe"
        };
        if (dialog.ShowDialog(this) != true)
            return false;

        SavePikafishPath(dialog.FileName);
        return string.Equals(
            pikafishExecutablePath,
            System.IO.Path.GetFullPath(dialog.FileName),
            StringComparison.OrdinalIgnoreCase);
    }

    private void Settings_Expanded(object sender, RoutedEventArgs e)
    {
        if (!expandedSettingsHeightApplied)
        {
            windowHeightBeforeSettingsExpansion = Height;
            expandedSettingsHeightApplied = true;
        }
        ResizeWindowHeight(760);
    }

    private void Settings_Collapsed(object sender, RoutedEventArgs e)
    {
        if (!expandedSettingsHeightApplied)
            return;

        ResizeWindowHeight(windowHeightBeforeSettingsExpansion);
        expandedSettingsHeightApplied = false;
    }

    private void ResizeWindowHeight(double requestedHeight)
    {
        var workArea = SystemParameters.WorkArea;
        Height = Math.Min(requestedHeight, Math.Max(MinHeight, workArea.Height - 24));
        var minTop = workArea.Top + 12;
        var maxTop = Math.Max(minTop, workArea.Bottom - Height - 12);
        Top = Math.Clamp(Top, minTop, maxTop);
    }

    private void UseBuiltInEngine_Click(object sender, RoutedEventArgs e)
    {
        if (pikafishExecutablePath is null)
            return;

        var choice = MessageBox.Show(
            this,
            "切换到内置引擎可能降低棋力。确定暂时切换吗？",
            "确认使用内置引擎",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (choice == MessageBoxResult.Yes)
            SavePikafishPath(null);
    }

    private void SavePikafishPath(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path) && !File.Exists(path))
        {
            SetStatus("所选棋力引擎文件不存在。", false);
            return;
        }

        var restartRecommendation = thinking;
        var refreshCurrentPositionScore = lastBoard is not null &&
                                          sideToMove == -1 &&
                                          !minimizedPaused &&
                                          !manualPaused &&
                                          !automaticRecoveryPending &&
                                          correctionBoard is null &&
                                          !manualCorrectionActive &&
                                          XiangqiEngine.IsValidPosition(lastBoard);
        try
        {
            engineSettingsStore.Save(
                path, thinkingTimeSeconds, cleanupBeforeStartup, analysisFontSize);
        }
        catch (Exception ex) when (IsEngineSettingsException(ex) || ex is ArgumentException or NotSupportedException)
        {
            SetStatus($"无法保存引擎设置：{ex.Message}", false);
            return;
        }

        pikafishExecutablePath = string.IsNullOrWhiteSpace(path) ? null : System.IO.Path.GetFullPath(path);
        UpdateEngineSelectionButtonStyles();
        if (restartRecommendation || refreshCurrentPositionScore)
            InvalidateAnalysis();
        recommendationFailureBoard = null;
        recommendationFailureSideToMove = 0;
        if (pikafishExecutablePath is null)
            _ = StopPikafishSessionAsync();
        engineSettingsWarning = null;
        SetStatus(pikafishExecutablePath is null
            ? "已切换到内置棋力引擎。"
            : "Pikafish 设置已保存；若引擎报错，助手会停止分析并提示原因，不会自动切换引擎。", timer.IsEnabled);

        if (!restartRecommendation && lastBoard is not null && sideToMove == OurSide &&
            !suppressHint && !minimizedPaused && !manualPaused)
            Recommend((char[])lastBoard.Clone());
        else if (!restartRecommendation && refreshCurrentPositionScore &&
                 lastBoard is not null && sideToMove == -1)
            AnalyzeCurrentWinProbability((char[])lastBoard.Clone(), sideToMove);
    }

    private void UpdateEngineSelectionButtonStyles()
    {
        var selectedStyle = (Style)FindResource("PrimaryButton");
        var normalStyle = (Style)FindResource(typeof(System.Windows.Controls.Button));
        var pikafishSelected = pikafishExecutablePath is not null;
        SelectPikafishEngineButton.Style = pikafishSelected ? selectedStyle : normalStyle;
        UseBuiltInEngineButton.Style = pikafishSelected ? normalStyle : selectedStyle;
    }

    private async Task StopPikafishSessionAsync()
    {
        try
        {
            await pikafishSession.StopAsync();
        }
        catch (Exception ex) when (
            ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            SetStatus($"无法停止棋力引擎进程：{ex.Message}", timer.IsEnabled);
        }
    }

    private void SetBoardArea(Rect selected, Rect clientBounds)
    {
        RestoreSavedCalibrationForComparison();
        InvalidateAnalysis();
        timer.Stop();
        screenGridArea = null;
        if (!manualEdits.Any(value => value))
            correctionBoard = null;
        pendingBoard = null;
        pendingCount = 0;
        newGameOpeningCandidateFrames = 0;
        pendingNewGameOpeningMissingSquare = null;
        rejectedOpeningCandidateSignature = null;
        verifiedOpeningCandidateSignature = null;
        verifiedOpeningCandidateBoard = null;
        verifiedOpeningCandidateSideToMove = 0;
        timer.Interval = TimeSpan.FromMilliseconds(BasePollingIntervalMilliseconds);
        ClearLatestObservation();
        inferredSquares.Clear();
        correctionConflictSquares.Clear();
        calibrationComparisonPending = manuallyConfirmedBoard is not null &&
                                       !manuallyConfirmedPositionIsRuleInvalid;
        automaticRecoveryPending = false;
        automaticRecoveryUnresolvedFrames = 0;
        captureVisualConfirmationFrames = 0;
        expeditePolling = LatestTrustedPositionNode is not null ||
                          manuallyConfirmedBoard is not null ||
                          lastBoard is not null;
        allowResync = false;
        currentHint = null;
        suppressHint = true;
        hintOverlay.Clear();
        boardArea = selected;
        relativeArea = ScreenTools.ToRelativeArea(selected, clientBounds);
        var existingBoard = correctionBoard ?? lastBoard ?? manuallyConfirmedBoard;
        BoardCanvas.IsHitTestVisible = existingBoard is not null;
        RenderBoard(existingBoard);
        PieceCountText.Text = existingBoard is null
            ? "等待稳定画面"
            : $"{existingBoard.Count(piece => piece != '\0')} 枚棋子 · 正在对照校正";
        MoveText.Text = "扫描中…";
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (manualPaused)
        {
            ResetObservationContinuity();
            manualPaused = false;
            minimizedPaused = false;
            if (selectedWindow != IntPtr.Zero)
            {
                timer.Start();
                SetStatus("监控已恢复；游戏最小化时会自动暂停。", true);
                if (!allowResync && lastBoard is not null && sideToMove == OurSide)
                    Recommend((char[])lastBoard.Clone());
            }
            else
                SetStatus("请先选择游戏窗口。", false);
        }
        else if (minimizedPaused)
        {
            manualPaused = true;
            minimizedPaused = false;
            allowResync = true;
            InvalidateAnalysis();
            SetStatus("监控已手动暂停。点击“恢复监控”继续。", false);
        }
        else
        {
            ResetObservationContinuity();
            manualPaused = true;
            minimizedPaused = false;
            allowResync = true;
            timer.Stop();
            InvalidateAnalysis();
            SetStatus("监控已手动暂停。点击“恢复监控”继续。", false);
        }
    }

    private void WatchWindowState(object? sender, EventArgs e)
    {
        var handle = selectedWindow;
        if (handle == IntPtr.Zero)
        {
            windowStateTimer.Stop();
            return;
        }
        if (ScreenTools.IsMinimized(handle))
        {
            PauseForMinimizedGameWindow();
            return;
        }

        if (ScreenTools.GetBounds(handle) is null)
        {
            timer.Stop();
            windowStateTimer.Stop();
            InvalidateAnalysis();
            lastBoard = null;
            ClearManualConfirmation();
            ResetObservationContinuity();
            correctionBoard = null;
            allowResync = false;
            currentHint = null;
            hintOverlay.Clear();
            SetStatus("游戏窗口已关闭，请刷新窗口列表后重新选择。", false);
            return;
        }

        HandleTargetForegroundChanged(ScreenTools.IsForegroundWindow(handle));
        if (minimizedPaused && !manualPaused)
            ResumeFromMinimizedGameWindow();
        else if (!manualPaused && currentHint is not null && sideToMove == OurSide)
            EnsureHintAnimation();
    }

    private void HandleTargetForegroundChanged(bool isForeground)
    {
        if (isForeground && !targetWindowWasForeground && !manualPaused)
        {
            expeditePolling = true;
            if (boardArea is null)
                lastAutoScan = DateTime.MinValue;
            SetPollingIntervalForSide();
        }
        targetWindowWasForeground = isForeground;
    }

    private void PauseForMinimizedGameWindow()
    {
        if (manualPaused || minimizedPaused)
            return;

        minimizedPaused = true;
        targetWindowWasForeground = false;
        ResetObservationContinuity();
        timer.Stop();
        InvalidateAnalysis();
        currentHint = null;
        suppressHint = true;
        hintOverlay.Clear();
        SetStatus("游戏窗口已最小化，监控已暂停；还原后将重新识别并恢复分析。", false);
    }

    private void ResumeFromMinimizedGameWindow()
    {
        minimizedPaused = false;
        expeditePolling = true;
        pendingBoard = null;
        pendingCount = 0;
        newGameOpeningCandidateFrames = 0;
        pendingNewGameOpeningMissingSquare = null;
        lastAutoScan = DateTime.MinValue;
        lastVisibleCapture = DateTime.MinValue;

        var hasBoard = lastBoard is not null ||
                       manuallyConfirmedBoard is not null ||
                       correctionBoard is not null;
        if (!hasBoard)
        {
            boardArea = null;
            relativeArea = Rect.Empty;
            screenGridArea = null;
            ClearLatestObservation();
            inferredSquares.Clear();
            correctionConflictSquares.Clear();
            BoardCanvas.IsHitTestVisible = false;
            RenderBoard(new char[90]);
            PieceCountText.Text = "重新定位棋盘";
            MoveText.Text = "正在重新识别棋盘…";
        }
        else
            MoveText.Text = "正在复核当前棋盘…";

        timer.Interval = TimeSpan.FromMilliseconds(PendingPollingIntervalMilliseconds);
        timer.Start();
        SetStatus(hasBoard
            ? "游戏窗口已还原，正在用可信局面增量识别并恢复分析。"
            : "游戏窗口已还原，正在重新定位并识别棋盘。", true);
    }

    private IntPtr WindowMessageHook(
        IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmHotKey = 0x0312;
        if (message == WmHotKey && wParam.ToInt32() == TurnHotKeyId)
        {
            handled = true;
            MyTurn_Click(this, new RoutedEventArgs());
        }
        return IntPtr.Zero;
    }

    private void PlaceInTopRight()
    {
        var workArea = SystemParameters.WorkArea;
        Left = Math.Max(workArea.Left, workArea.Right - Width - 12);
        Top = workArea.Top + 12;
    }

    private async void PollBoard(object? sender, EventArgs e)
    {
        if (polling)
        {
            boardScanDiagnostics.WriteThrottled(
                "poll-busy", TimeSpan.FromSeconds(10), "poll-busy",
                $"activeScan={boardScanSequence} elapsedMs={(DateTime.UtcNow - boardScanStartedAt).TotalMilliseconds:0}");
            ReportBoardDiagnosticsFailure();
            return;
        }
        if (selectedWindow == IntPtr.Zero)
            return;

        var handle = selectedWindow;
        if (ScreenTools.IsMinimized(handle))
        {
            PauseForMinimizedGameWindow();
            return;
        }

        var windowBounds = ScreenTools.GetBounds(handle);
        if (windowBounds is null)
        {
            InvalidateAnalysis();
            lastBoard = null;
            ClearManualConfirmation();
            ResetObservationContinuity();
            correctionBoard = null;
            allowResync = false;
            currentHint = null;
            inferredSquares.Clear();
            timer.Stop();
            windowStateTimer.Stop();
            hintOverlay.Clear();
            SetStatus("游戏窗口已关闭，请重新选择。", false);
            return;
        }

        var clientBounds = ScreenTools.GetClientBounds(handle);
        if (clientBounds is null)
        {
            ResetObservationContinuity();
            ClearStaleHint();
            SetStatus("无法读取游戏窗口客户区，暂时无法识别。", true);
            return;
        }

        var autoLocate = boardArea is null;
        if (autoLocate && DateTime.UtcNow - lastAutoScan < TimeSpan.FromSeconds(1))
            return;

        var tryVisibleCapture = autoLocate && DateTime.UtcNow - lastVisibleCapture >= TimeSpan.FromSeconds(4);
        if (autoLocate)
            lastAutoScan = DateTime.UtcNow;
        if (tryVisibleCapture)
            lastVisibleCapture = DateTime.UtcNow;

        var revision = analysisRevision;
        var areaSnapshot = relativeArea;
        var visionSnapshot = vision;
        var hintOverlayHandle = hintOverlay.Handle;
        var allowOrientationInference = ShouldAllowOrientationInference();
        var baselineSnapshot = LatestTrustedPositionNode?.Board ??
                               manuallyConfirmedBoard ??
                               lastBoard;
        if (baselineSnapshot is not null)
        {
            baselineSnapshot = (char[])baselineSnapshot.Clone();
            if (!XiangqiEngine.IsValidPosition(baselineSnapshot))
                baselineSnapshot = null;
        }
        var bottomSideOverride = GetBottomSideOverride(baselineSnapshot);
        currentScanWasIncremental = baselineSnapshot is not null;
        var scanId = Interlocked.Increment(ref boardScanSequence);
        boardScanStartedAt = DateTime.UtcNow;
        boardScanDiagnostics.WriteThrottled(
            "scan-start", TimeSpan.FromSeconds(10), "scan-start",
            $"id={scanId} autoLocate={autoLocate} visibleFallback={tryVisibleCapture} " +
            $"expeditePolling={expeditePolling} " +
            $"baseline={(baselineSnapshot is null ? "none" : "trusted")}");
        var restoreHintAfterCapture = false;
        void LogCaptureDiagnostic(string details) =>
            boardScanDiagnostics.WriteThrottled(
                $"capture-{details.Split(' ')[0]}",
                TimeSpan.FromSeconds(15),
                "capture",
                $"id={scanId} {details}");
        void HideHintForVisibleCapture() =>
            Dispatcher.Invoke(() => restoreHintAfterCapture = hintOverlay.HideForCapture());
        void RestoreHintAfterVisibleCapture() =>
            Dispatcher.Invoke(() =>
            {
                if (!restoreHintAfterCapture)
                    return;
                restoreHintAfterCapture = false;
                EnsureHintAnimation();
            });
        polling = true;
        try
        {
            var result = await Task.Run(() =>
                CaptureAndReadBoard(handle, clientBounds.Value, areaSnapshot, autoLocate, tryVisibleCapture,
                    baselineSnapshot, bottomSideOverride, allowOrientationInference,
                    hintOverlayHandle, visionSnapshot,
                    HideHintForVisibleCapture, RestoreHintAfterVisibleCapture,
                    LogCaptureDiagnostic, scanId));
            var imageSize = result.Image is null
                ? "none"
                : $"{result.Image.PixelWidth}x{result.Image.PixelHeight}";
            boardScanDiagnostics.WriteThrottled(
                result.Board is null ? "scan-no-board" : "scan-read",
                TimeSpan.FromSeconds(10),
                result.Board is null ? "scan-no-board" : "scan-read",
                $"id={scanId} image={imageSize} area={(result.Area.HasValue ? "found" : "none")} " +
                $"pieces={result.PieceCount} uncertain={result.UncertainSquares.Length} " +
                $"orientationReliable={result.SideOrientationIsReliable} " +
                $"recognitionMode={result.RecognitionMode}");
            if (result.Board is not null && result.PieceScores.Count > 0)
                boardScanDiagnostics.WriteThrottled(
                    "recognition-confidence", TimeSpan.FromSeconds(10), "recognition-confidence",
                    $"id={scanId} {DescribeRookHorseConfidence(result)}");
            if (handle != selectedWindow || !timer.IsEnabled || revision != analysisRevision ||
                ScreenTools.GetBounds(handle) != windowBounds ||
                ScreenTools.GetClientBounds(handle) != clientBounds)
                return;
            if (result.RelativeArea is Rect detectedArea)
            {
                relativeArea = detectedArea;
                SetStatus("自动定位到棋盘，正在识别棋子…", true);
            }
            if (result.Image is null || result.Board is null || result.Area is not Rect area)
            {
                ResetObservationContinuity();
                if (manuallyConfirmedPositionIsRuleInvalid && manuallyConfirmedBoard is not null)
                {
                    lastBoard = (char[])manuallyConfirmedBoard.Clone();
                    correctionBoard = null;
                    inferredSquares.Clear();
                    BoardCanvas.IsHitTestVisible = true;
                    PieceCountText.Text = $"{lastBoard.Count(piece => piece != '\0')} 枚棋子 · 手动确认";
                    MoveText.Text = "已完成校正 · 等待棋盘";
                    RenderBoard(lastBoard);
                    SetStatus("已保留手动确认的棋盘；当前画面未识别到棋盘，圈标不会重新出现。", true);
                    return;
                }
                if (manuallyConfirmedBoard is not null)
                {
                    ShowTrustedCalibrationWaitingForBoard();
                    return;
                }
                ClearStaleHint();
                inferredSquares.Clear();
                correctionBoard = null;
                BoardCanvas.IsHitTestVisible = false;
                RenderBoard(new char[90], inferredSquares);
                PieceCountText.Text = "自动扫描中";
                MoveText.Text = "未识别棋盘";
                SetStatus("已读取窗口画面，暂未找到 9×10 棋盘。请点“框选棋盘”手动指定区域。", true);
                return;
            }

            var startingPosition = XiangqiEngine.StartingPosition();
            var baselineSideToMove = LatestTrustedPositionNode?.SideToMove ??
                (manuallyConfirmedBoard is null ? sideToMove : manuallyConfirmedSideToMove);
            var isPotentialOpeningLine = baselineSnapshot is not null &&
                !manualEdits.Any(value => value) &&
                HasPreviousGameState(startingPosition) &&
                OpeningPositionDetector.IsPotentialOpeningLineOccupancy(result.OccupiedSquares) &&
                (!baselineSnapshot.SequenceEqual(result.Board) ||
                 !result.SideOrientationIsReliable);
            var followsTrustedEarlyGameLine = baselineSnapshot is { } trustedBaseline &&
                isPotentialOpeningLine &&
                OpeningPositionDetector.IsLegalContinuation(
                    trustedBaseline, result.Board, baselineSideToMove);
            if (!isPotentialOpeningLine || followsTrustedEarlyGameLine)
            {
                verifiedOpeningCandidateSignature = null;
                verifiedOpeningCandidateBoard = null;
                verifiedOpeningCandidateSideToMove = 0;
            }
            string? openingCandidateSignature = null;
            char[]? cachedOpeningCandidateBoard = null;
            var cachedOpeningCandidateSideToMove = 0;
            var openingCandidateIdentityVerified = baselineSnapshot is null;
            if (ShouldReclassifyPotentialOpeningLine(
                    isPotentialOpeningLine,
                    followsTrustedEarlyGameLine))
            {
                openingCandidateSignature = CreateOpeningCandidateSignature(result);
                if (CanReuseOpeningCandidateIdentity(
                        result.SideOrientationIsReliable,
                        string.Equals(
                            openingCandidateSignature,
                            verifiedOpeningCandidateSignature,
                            StringComparison.Ordinal)))
                {
                    cachedOpeningCandidateBoard = verifiedOpeningCandidateBoard is null
                        ? null
                        : (char[])verifiedOpeningCandidateBoard.Clone();
                    cachedOpeningCandidateSideToMove = verifiedOpeningCandidateSideToMove;
                    openingCandidateIdentityVerified = true;
                }
                else if (!result.SideOrientationIsReliable ||
                         !string.Equals(
                             openingCandidateSignature,
                             rejectedOpeningCandidateSignature,
                             StringComparison.Ordinal))
                {
                    result = await Task.Run(() =>
                        ReclassifyOpeningCandidate(result, visionSnapshot));
                    openingCandidateIdentityVerified = true;
                    if (handle != selectedWindow || !timer.IsEnabled ||
                        revision != analysisRevision ||
                        ScreenTools.GetBounds(handle) != windowBounds ||
                        ScreenTools.GetClientBounds(handle) != clientBounds)
                        return;
                }
            }
            if (result.Image is null || result.Board is null)
                throw new InvalidOperationException(
                    "Opening candidate reclassification unexpectedly returned an incomplete board read.");
            var recognizedImage = result.Image;
            var recognizedBoard = result.Board;

            var detectedBottomSideIsBlack = result.BottomSideIsBlack;
            boardArea = area;
            var oldGridArea = screenGridArea;
            var detectedScreenGrid = GetScreenGrid(area, recognizedImage, result.Grid);

            var trustedOrientationBoard =
                LatestTrustedPositionNode?.Board ?? manuallyConfirmedBoard ?? lastBoard;
            var possibleNewGameOpening =
                IsPossibleNewGameOpening(startingPosition, result.OccupiedSquares);
            if (!result.SideOrientationIsReliable &&
                openingCandidateSignature is null &&
                TryUseTrustedOrientationAfterAmbiguousResync(
                    result.SideOrientationIsReliable, trustedOrientationBoard,
                    bottomSideOverride, result.BottomSideIsBlack, result.OccupiedSquares))
            {
                result = result with { SideOrientationIsReliable = true };
                SetStatus("当前帧方向证据不足，已沿用最近可信方向继续识别。", true);
            }

            char[]? orientationRecoveryObservedBoard = null;
            if (!result.SideOrientationIsReliable &&
                openingCandidateSignature is null &&
                !manualEdits.Any(value => value) &&
                trustedOrientationBoard is { Length: 90 } &&
                bottomSideOverride is bool trustedBottomSideIsBlack &&
                TryRecoverSingleMoveWithTrustedOrientation(
                    trustedOrientationBoard,
                    trustedBottomSideIsBlack,
                    result.BottomSideIsBlack,
                    recognizedBoard,
                    result.OccupiedSquares,
                    result.UncertainSquares.ToHashSet(),
                    LatestTrustedPositionNode?.SideToMove ??
                        (manuallyConfirmedBoard is null ? sideToMove : manuallyConfirmedSideToMove),
                    result.PieceScores,
                    out var recoveredBoard,
                    out var recoveredMovingSide,
                    out var recoveredMove))
            {
                orientationRecoveryObservedBoard = (char[])recognizedBoard.Clone();
                recognizedBoard = recoveredBoard;
                result = result with
                {
                    Board = recoveredBoard,
                    PieceCount = recoveredBoard.Count(piece => piece != '\0'),
                    UncertainSquares = Array.Empty<int>(),
                    BottomSideIsBlack = trustedBottomSideIsBlack,
                    SideOrientationIsReliable = true,
                    RecognitionMode = "可信棋盘+唯一合法走法"
                };
                detectedBottomSideIsBlack = trustedBottomSideIsBlack;
                boardScanDiagnostics.Write(
                    "orientation-legal-recovery",
                    $"id={scanId} side={recoveredMovingSide} " +
                    $"move={recoveredMove.From}->{recoveredMove.To}");
            }

            if (!result.SideOrientationIsReliable)
            {
                newGameOpeningCandidateFrames = 0;
                pendingNewGameOpeningMissingSquare = null;
                boardScanDiagnostics.WriteThrottled(
                    "orientation-unreliable", TimeSpan.FromSeconds(10), "orientation-unreliable",
                    $"id={scanId} occupied={result.OccupiedSquares.Count(occupied => occupied)} " +
                    $"autoLocate={autoLocate}");
                ShowOrientationUncertainBoard(trustedOrientationBoard, result.OccupiedSquares);
                return;
            }

            latestObservedBoard = (char[])recognizedBoard.Clone();
            latestObservedImage = recognizedImage;
            latestObservedGrid = result.Grid;
            latestObservedOccupancy = (bool[])result.OccupiedSquares.Clone();
            latestObservedPieceScores = result.PieceScores;
            latestObservedUncertainSquares = (int[])result.UncertainSquares.Clone();
            latestObservationAt = DateTime.UtcNow;
            latestRecognitionMode = result.RecognitionMode;
            UpdateRecognitionSummary();
            AdoptObservedOrientationForUntrustedBoard(detectedBottomSideIsBlack);
            var matchesStartingOccupancy =
                OpeningPositionDetector.MatchesOpeningOccupancy(result.OccupiedSquares) ||
                OpeningPositionDetector.IsPotentialOpeningLineOccupancy(result.OccupiedSquares);
            var isExactStandardOpening =
                OpeningPositionDetector.MatchesExactOpeningOccupancy(result.OccupiedSquares) &&
                recognizedBoard.SequenceEqual(startingPosition);

            if (manuallyConfirmedPositionIsRuleInvalid && manuallyConfirmedBoard is not null &&
                !matchesStartingOccupancy)
            {
                lastBoard = (char[])manuallyConfirmedBoard.Clone();
                correctionBoard = null;
                pendingBoard = null;
                pendingCount = 0;
                inferredSquares.Clear();
                BoardCanvas.IsHitTestVisible = true;
                PieceCountText.Text = $"{lastBoard.Count(piece => piece != '\0')} 枚棋子 · 手动确认";
                MoveText.Text = "已完成校正 · 暂无推荐";
                RenderBoard(lastBoard);
                SetStatus($"当前棋盘已按手动确认记录，圈标已清除；{XiangqiEngine.GetPositionValidationError(lastBoard)} 暂不计算推荐，可继续手动校正。",
                    true);
                return;
            }

            var board = recognizedBoard;
            for (var i = 0; i < board.Length; i++)
                if (manualEdits[i]) board[i] = manualPieces[i];
            PieceCountText.Text = $"{board.Count(piece => piece != '\0')} 枚棋子 · 9 × 10";
            var uncertainSquares = result.UncertainSquares
                .Where(square => !manualEdits[square])
                .ToHashSet();
            for (var square = 0; square < board.Length; square++)
                if (!manualEdits[square] && (board[square] != '\0') != result.OccupiedSquares[square])
                    uncertainSquares.Add(square);

            if (inferredNewGameOpeningSquare is int observedInferredSquare &&
                result.OccupiedSquares[observedInferredSquare] &&
                board[observedInferredSquare] == startingPosition[observedInferredSquare])
            {
                inferredNewGameOpeningSquare = null;
                inferredSquares.Remove(observedInferredSquare);
            }
            var isNewGameOpening = IsNewGameOpening(startingPosition, result.OccupiedSquares);
            char[]? resolvedNewGameOpeningLine = null;
            var resolvedNewGameOpeningSide = 0;
            if (!isNewGameOpening &&
                openingCandidateIdentityVerified &&
                HasPreviousGameState(startingPosition))
            {
                var openingLine = cachedOpeningCandidateBoard;
                var openingLineSide = cachedOpeningCandidateSideToMove;
                if (openingLine is null &&
                    OpeningPositionDetector.TryResolveOpeningPosition(
                        board, result.OccupiedSquares, uncertainSquares,
                        result.PieceScores,
                        out var resolvedOpeningLine, out var resolvedOpeningSide,
                        GetOpeningSideToMove(result.BottomSideIsBlack)))
                {
                    openingLine = resolvedOpeningLine;
                    openingLineSide = resolvedOpeningSide;
                }
                var previousTrustedPosition =
                    LatestTrustedPositionNode?.Board ?? manuallyConfirmedBoard ?? lastBoard;
                var previousSideToMove = LatestTrustedPositionNode?.SideToMove ??
                    (manuallyConfirmedBoard is null ? sideToMove : manuallyConfirmedSideToMove);
                var isRecentLegalContinuation = openingLine is not null &&
                    previousTrustedPosition is not null &&
                    OpeningPositionDetector.IsLegalContinuation(
                        previousTrustedPosition, openingLine, previousSideToMove);
                if (openingLine is not null &&
                    !isRecentLegalContinuation &&
                    (previousTrustedPosition is null ||
                     !previousTrustedPosition.SequenceEqual(openingLine)))
                {
                    resolvedNewGameOpeningLine = openingLine;
                    resolvedNewGameOpeningSide = openingLineSide;
                    rejectedOpeningCandidateSignature = null;
                    verifiedOpeningCandidateSignature = openingCandidateSignature;
                    verifiedOpeningCandidateBoard = (char[])openingLine.Clone();
                    verifiedOpeningCandidateSideToMove = openingLineSide;
                }
                else
                {
                    rejectedOpeningCandidateSignature = openingCandidateSignature;
                    verifiedOpeningCandidateSignature = null;
                    verifiedOpeningCandidateBoard = null;
                    verifiedOpeningCandidateSideToMove = 0;
                }
            }
            else if (openingCandidateIdentityVerified &&
                     openingCandidateSignature is not null)
            {
                rejectedOpeningCandidateSignature = openingCandidateSignature;
                verifiedOpeningCandidateSignature = null;
                verifiedOpeningCandidateBoard = null;
                verifiedOpeningCandidateSideToMove = 0;
            }
            var inferredOpeningSquare = -1;
            if (!manualEdits.Any(value => value) &&
                inferredNewGameOpeningSquare is int previouslyInferredSquare &&
                lastBoard is not null &&
                lastBoard.AsSpan().SequenceEqual(startingPosition) &&
                TryInferSingleMissingOpeningPiece(
                    board, result.OccupiedSquares, uncertainSquares, out var observedMissingSquare) &&
                observedMissingSquare == previouslyInferredSquare)
            {
                inferredOpeningSquare = observedMissingSquare;
            }
            else if (!manualEdits.Any(value => value) &&
                     possibleNewGameOpening &&
                     !currentScanWasIncremental &&
                     TryInferSingleMissingOpeningPiece(
                         board, result.OccupiedSquares, uncertainSquares, out var candidateMissingSquare))
            {
                inferredOpeningSquare = candidateMissingSquare;
            }

            var isNewGameRestartCandidate =
                isNewGameOpening ||
                resolvedNewGameOpeningLine is not null ||
                inferredOpeningSquare >= 0 && possibleNewGameOpening;
            var isNewGameOpeningCandidate =
                isNewGameOpening ||
                resolvedNewGameOpeningLine is not null ||
                inferredOpeningSquare >= 0;
            if (isNewGameRestartCandidate)
            {
                latestRecognitionMode = resolvedNewGameOpeningLine is not null
                    ? "新局开局着数恢复"
                    : "新局开局候选";
                UpdateRecognitionSummary();
            }
            if (isNewGameOpeningCandidate)
            {
                var candidateMissingSquare = resolvedNewGameOpeningLine is not null
                    ? -2
                    : inferredOpeningSquare >= 0
                        ? inferredOpeningSquare
                        : (int?)null;
                if (pendingNewGameOpeningMissingSquare == candidateMissingSquare)
                    newGameOpeningCandidateFrames++;
                else
                {
                    pendingNewGameOpeningMissingSquare = candidateMissingSquare;
                    newGameOpeningCandidateFrames = 1;
                }
            }
            else
            {
                newGameOpeningCandidateFrames = 0;
                pendingNewGameOpeningMissingSquare = null;
            }
            if (inferredOpeningSquare >= 0)
            {
                board = (char[])startingPosition.Clone();
                uncertainSquares.Clear();
            }
            var trustedNode = LatestTrustedPositionNode;
            var hasTrustedPosition = trustedNode is not null || manuallyConfirmedBoard is not null;
            var referenceBoard = trustedNode?.Board ?? manuallyConfirmedBoard ?? lastBoard;
            var expectedFirstSide = trustedNode?.SideToMove ??
                (manuallyConfirmedBoard is null ? sideToMove : manuallyConfirmedSideToMove);
            var trackingOccupancy = result.OccupiedSquares;
            if (!manualEdits.Any(value => value) &&
                inferredNewGameOpeningSquare is int inferredSquare &&
                referenceBoard is not null &&
                referenceBoard[inferredSquare] != '\0' &&
                !trackingOccupancy[inferredSquare] &&
                uncertainSquares.Contains(inferredSquare))
            {
                var observationTracksInferredPieceMove =
                    XiangqiEngine.TryTrackPositionFromObservationWithDiagnostics(
                        referenceBoard, board, trackingOccupancy,
                        out _, out var inferredPieceMovingSide, out var inferredPieceMove,
                        out _, uncertainSquares, expectedFirstSide,
                        hasTrustedPosition, result.PieceScores) &&
                    inferredPieceMovingSide is 1 or -1 &&
                    inferredPieceMove.From == inferredSquare;
                if (observationTracksInferredPieceMove)
                {
                    inferredNewGameOpeningSquare = null;
                    inferredSquares.Remove(inferredSquare);
                }
                else
                {
                    trackingOccupancy = (bool[])trackingOccupancy.Clone();
                    trackingOccupancy[inferredSquare] = true;
                    board[inferredSquare] = referenceBoard[inferredSquare];
                    uncertainSquares.Remove(inferredSquare);
                }
            }
            if (inferredOpeningSquare < 0 &&
                referenceBoard is not null && correctionBoard is null && !manualEdits.Any(value => value) &&
                XiangqiEngine.TryPreservePositionDuringPieceLift(
                    referenceBoard, board, trackingOccupancy, uncertainSquares, out var stablePosition))
            {
                pendingBoard = null;
                pendingCount = 0;
                board = stablePosition;
                inferredSquares.Clear();
                BoardCanvas.IsHitTestVisible = false;
                PieceCountText.Text = $"{board.Count(piece => piece != '\0')} 枚棋子 · 棋子抬起中";
                RenderBoard(board);
                SetStatus("检测到棋子暂时离开棋点，保持上次确认局面；落子后自动更新推荐。", true);
                if (sideToMove == OurSide && currentHint is null && !thinking)
                    Recommend((char[])board.Clone());
                EnsureHintAnimation();
                return;
            }

            var legallyInferred = false;
            var occupancyConfirmed = false;
            var verifiedMovingSide = 0;
            var recoveredFromHistory = false;
            var recoveredHistorySideToMove = 0;
            var trackingFailure = PositionTrackingFailureReason.None;
            if (isNewGameRestartCandidate)
            {
                expeditePolling = true;
                board = resolvedNewGameOpeningLine is not null
                    ? (char[])resolvedNewGameOpeningLine.Clone()
                    : (char[])startingPosition.Clone();
                uncertainSquares.Clear();
                occupancyConfirmed = true;
                positionRecoveryDiagnostic = null;
            }
            else if (lastBoard is null && !manualEdits.Any(value => value) &&
                OpeningPositionDetector.MatchesExactOpeningOccupancy(result.OccupiedSquares))
            {
                board = (char[])startingPosition.Clone();
                uncertainSquares.Clear();
                occupancyConfirmed = true;
            }
            else if ((correctionBoard is null || hasTrustedPosition) &&
                     !manualEdits.Any(value => value) &&
                     referenceBoard is not null)
            {
                uncertainSquares.UnionWith(
                    FindStaleCaptureSquares(referenceBoard, board, trackingOccupancy));
                var recentHistoryPosition = Array.Empty<char>();
                var recentHistorySideToMove = 0;
                var matchedRecentHistory = hasTrustedPosition &&
                    TryTrackFromTrustedHistory(
                        board, trackingOccupancy, uncertainSquares,
                        out recentHistoryPosition, out recentHistorySideToMove,
                        allowMultiPlyRecovery: false) &&
                    !recentHistoryPosition.SequenceEqual(referenceBoard);
                if (matchedRecentHistory)
                {
                    positionRecoveryDiagnostic = null;
                    board = recentHistoryPosition;
                    uncertainSquares.Clear();
                    legallyInferred = true;
                    occupancyConfirmed = true;
                    recoveredFromHistory = true;
                    recoveredHistorySideToMove = recentHistorySideToMove;
                }
                else if (XiangqiEngine.TryTrackPositionFromObservationWithDiagnostics(
                        referenceBoard, board, trackingOccupancy, out var trackedPosition,
                        out var trackedSide, out _, out trackingFailure, uncertainSquares,
                        expectedFirstSide, hasTrustedPosition, result.PieceScores))
                {
                    positionRecoveryDiagnostic = null;
                    board = trackedPosition;
                    uncertainSquares.Clear();
                    verifiedMovingSide = trackedSide;
                    legallyInferred = trackedSide != 0;
                    occupancyConfirmed = true;
                }
                else if (hasTrustedPosition &&
                         TryTrackFromTrustedHistory(
                             board, trackingOccupancy, uncertainSquares,
                             out var historyPosition, out recoveredHistorySideToMove))
                {
                    positionRecoveryDiagnostic = null;
                    board = historyPosition;
                    uncertainSquares.Clear();
                    legallyInferred = true;
                    occupancyConfirmed = true;
                    recoveredFromHistory = true;
                }
                else
                    positionRecoveryDiagnostic = DescribeTrackingFailure(trackingFailure);
            }
            var occupancyDifferences = referenceBoard is null
                ? Array.Empty<int>()
                : Enumerable.Range(0, referenceBoard.Length)
                    .Where(square =>
                        (referenceBoard[square] != '\0') != result.OccupiedSquares[square])
                    .ToArray();
            var pieceIdentityDifferences = referenceBoard is null
                ? Array.Empty<string>()
                : Enumerable.Range(0, referenceBoard.Length)
                    .Where(square =>
                        result.OccupiedSquares[square] &&
                        referenceBoard[square] != '\0' &&
                        result.Board[square] != '\0' &&
                        referenceBoard[square] != result.Board[square])
                    .Select(square => $"{square}:{referenceBoard[square]}>{result.Board[square]}")
                    .ToArray();
            var captureObservationBoard = orientationRecoveryObservedBoard ?? board;
            var captureVisuallyConfirmed = referenceBoard is null ||
                XiangqiEngine.IsCaptureObservationVisuallyConfirmed(
                    referenceBoard, captureObservationBoard, trackingOccupancy, result.PieceScores);
            if (referenceBoard is not null &&
                (occupancyDifferences.Length > 0 ||
                 pieceIdentityDifferences.Length > 0 ||
                 result.UncertainSquares.Length > 0))
            {
                boardScanDiagnostics.WriteThrottled(
                    "position-observation", TimeSpan.FromSeconds(2), "position-observation",
                    $"id={scanId} trustedPieces={referenceBoard.Count(piece => piece != '\0')} " +
                    $"observedPieces={result.PieceCount} occupancyDelta=[{string.Join(",", occupancyDifferences)}] " +
                    $"identityDelta=[{string.Join(",", pieceIdentityDifferences)}] " +
                    $"rawUncertain=[{string.Join(",", result.UncertainSquares)}] " +
                    $"tracking={trackingFailure} resolved={occupancyConfirmed} history={recoveredFromHistory} " +
                    $"captureVisual={captureVisuallyConfirmed}");
            }
            if (!isNewGameOpeningCandidate && !captureVisuallyConfirmed)
            {
                WaitForCaptureVisualConfirmation();
                return;
            }
            captureVisualConfirmationFrames = 0;
            if (occupancyConfirmed)
            {
                automaticRecoveryPending = false;
                automaticRecoveryUnresolvedFrames = 0;
                captureVisualConfirmationFrames = 0;
                PieceCountText.Text = $"{board.Count(piece => piece != '\0')} 枚棋子 · 占位/规则已校验";
            }

            if (uncertainSquares.Count > 0)
            {
                inferredSquares.Clear();
                inferredSquares.UnionWith(uncertainSquares);
                if (calibrationComparisonPending && manuallyConfirmedBoard is not null)
                    inferredSquares.RemoveWhere(square => board[square] == manuallyConfirmedBoard[square]);
                BoardCanvas.IsHitTestVisible = false;

                var resolved = false;
                if (referenceBoard is not null)
                {
                    var occupancyUnchanged = Enumerable.Range(0, referenceBoard.Length)
                        .All(square => (referenceBoard[square] != '\0') == trackingOccupancy[square]);
                    if (occupancyUnchanged &&
                        MatchesReliableSquares(referenceBoard, board, uncertainSquares))
                    {
                        board = (char[])referenceBoard.Clone();
                        resolved = true;
                        inferredSquares.Clear();
                    }
                    else if (XiangqiEngine.TryInferLegalMoveFromPartialPosition(
                                 referenceBoard, board, trackingOccupancy, uncertainSquares,
                                 out var inferred, out var inferredSide, out var inferredMove,
                                 expectedFirstSide) &&
                             !trackingOccupancy[inferredMove.From] &&
                             trackingOccupancy[inferredMove.To] &&
                             (uncertainSquares.Contains(inferredMove.To) ||
                              char.IsUpper(board[inferredMove.To]) ==
                              char.IsUpper(referenceBoard[inferredMove.From])))
                    {
                        board = inferred;
                        uncertainSquares.Clear();
                        inferredSquares.Clear();
                        resolved = true;
                        verifiedMovingSide = inferredSide;
                        legallyInferred = true;
                    }
                }
                var canSeedFirstBoard = lastBoard is null && manuallyConfirmedBoard is null &&
                                        LatestTrustedPositionNode is null &&
                                        CanAutoConfirmInitialBoard(
                                            board, uncertainSquares, isExactStandardOpening);
                if (!resolved && !canSeedFirstBoard)
                {
                    if (!automaticRecoveryPending && ShouldCompareWithCalibration())
                    {
                        ShowCalibrationComparisonFallback(board);
                        return;
                    }
                    if (manuallyConfirmedBoard is not null)
                    {
                        ShowTrustedPositionAwaitingReliableObservation(board);
                        return;
                    }
                    PauseAnalysisForUnreliableObservation();
                    pendingBoard = null;
                    pendingCount = 0;
                    correctionBoard = (char[])board.Clone();
                    BoardCanvas.IsHitTestVisible = true;
                    PieceCountText.Text = $"{board.Count(piece => piece != '\0')} 枚棋子 · {uncertainSquares.Count} 处待推断";
                    MoveText.Text = "待校正 · 暂无推荐";
                    RenderBoard(board, inferredSquares);
                    SetStatus($"有 {uncertainSquares.Count} 处无法可靠识别。选择校正棋子后左键点对应格；右键清空。", true);
                    return;
                }
                PieceCountText.Text = resolved
                    ? $"{board.Count(piece => piece != '\0')} 枚棋子 · 可信校正已补全"
                    : $"{board.Count(piece => piece != '\0')} 枚棋子 · {uncertainSquares.Count} 处推断";
            }
            else
                inferredSquares.Clear();
            var inferredSquareToMark = inferredOpeningSquare;
            if (inferredSquareToMark < 0 &&
                inferredNewGameOpeningSquare is int retainedInferredSquare &&
                lastBoard is not null &&
                board[retainedInferredSquare] != '\0' &&
                board[retainedInferredSquare] == lastBoard[retainedInferredSquare] &&
                !result.OccupiedSquares[retainedInferredSquare])
                inferredSquareToMark = retainedInferredSquare;
            if (inferredSquareToMark >= 0)
                inferredSquares.Add(inferredSquareToMark);

            if (!occupancyConfirmed && result.PieceCount < 2)
            {
                if (!automaticRecoveryPending && ShouldCompareWithCalibration())
                {
                    ShowCalibrationComparisonFallback(board);
                    return;
                }
                if (manuallyConfirmedBoard is not null)
                {
                    ShowTrustedPositionAwaitingReliableObservation(board);
                    return;
                }
                PauseAnalysisForUnreliableObservation();
                pendingBoard = null;
                pendingCount = 0;
                correctionBoard = (char[])board.Clone();
                BoardCanvas.IsHitTestVisible = true;
                RenderBoard(board, inferredSquares);
                MoveText.Text = "棋子不足";
                SetStatus($"棋盘只识别到 {result.PieceCount} 枚棋子；可手动校正（左键循环修改，右键清空；Ctrl+右键精确替换）。", true);
                return;
            }
            if (!XiangqiEngine.IsValidPosition(board))
            {
                if (!automaticRecoveryPending && ShouldCompareWithCalibration())
                {
                    ShowCalibrationComparisonFallback(board);
                    return;
                }
                if (manuallyConfirmedBoard is not null)
                {
                    ShowTrustedPositionAwaitingReliableObservation(board);
                    return;
                }
                PauseAnalysisForUnreliableObservation();
                pendingBoard = null;
                pendingCount = 0;
                correctionBoard = (char[])board.Clone();
                BoardCanvas.IsHitTestVisible = true;
                RenderBoard(board, inferredSquares);
                MoveText.Text = "局面待确认";
                SetStatus($"识别局面不符合棋规：{XiangqiEngine.GetPositionValidationError(board)} 选择校正棋子后左键点格，右键清空；通过规则校验后恢复推荐。",
                    true);
                return;
            }

            if (!IsPositionStable(
                    board,
                    isNewGameRestartCandidate
                        ? RequiredOpeningCandidateStableFrames
                        : RequiredStableFrames))
            {
                ShowPendingPosition(isNewGameRestartCandidate);
                return;
            }

            expeditePolling = false;
            bottomIsBlack = detectedBottomSideIsBlack;
            screenGridArea = detectedScreenGrid;
            if (lastBoard is not null && lastBoard.SequenceEqual(board) &&
                currentHint is ChessMove existingHint && screenGridArea is Rect newGrid &&
                (!oldGridArea.HasValue || !NearlyEqual(oldGridArea.Value, newGrid, 1.0)))
                hintOverlay.ShowMove(newGrid, existingHint, false, ScreenTools.GetDpiScale(handle));

            if (isNewGameRestartCandidate &&
                newGameOpeningCandidateFrames >= RequiredOpeningCandidateStableFrames)
            {
                boardScanDiagnostics.Write(
                    "opening-confirmed",
                    $"id={scanId} stableFrames={newGameOpeningCandidateFrames} " +
                    $"inferredSquare={inferredOpeningSquare} bottomBlack={result.BottomSideIsBlack}");
                ResetGameTrackingState(clearBoardRegion: false);
                inferredNewGameOpeningSquare =
                    inferredOpeningSquare >= 0 ? inferredOpeningSquare : null;
                bottomIsBlack = result.BottomSideIsBlack;
                screenGridArea = GetScreenGrid(area, result.Image, result.Grid);
                latestObservedBoard = (char[])board.Clone();
                latestObservedOccupancy = (bool[])result.OccupiedSquares.Clone();
                latestObservedPieceScores = result.PieceScores;
                latestObservedUncertainSquares = resolvedNewGameOpeningLine is not null
                    ? Array.Empty<int>()
                    : (int[])result.UncertainSquares.Clone();
                latestObservationAt = DateTime.UtcNow;
                latestRecognitionMode = resolvedNewGameOpeningLine is not null
                    ? "新局开局着数恢复"
                    : "新局开局识别";
                UpdateRecognitionSummary();
                var confirmedNewGameBoard = resolvedNewGameOpeningLine is not null
                    ? (char[])resolvedNewGameOpeningLine.Clone()
                    : (char[])startingPosition.Clone();
                lastBoard = confirmedNewGameBoard;
                pendingBoard = (char[])confirmedNewGameBoard.Clone();
                pendingCount = 2;
                sideToMove = resolvedNewGameOpeningLine is not null
                    ? resolvedNewGameOpeningSide
                    : GetOpeningSideToMove(bottomIsBlack);
                suppressHint = false;
                var saveWarning = RecordTrustedPositionNode(
                    confirmedNewGameBoard, sideToMove, refreshSavedRecord: true);
                CalibrationStatusText.Text = "新局已识别";
                if (inferredOpeningSquare >= 0)
                    inferredSquares.Add(inferredOpeningSquare);
                var confirmedPieceCount = confirmedNewGameBoard.Count(piece => piece != '\0');
                PieceCountText.Text = resolvedNewGameOpeningLine is not null
                    ? $"{confirmedPieceCount} 枚棋子 · 已恢复新局开局着数"
                    : inferredOpeningSquare >= 0
                        ? "32 枚棋子 · 新局 · 1 处开局先验补全"
                        : "32 枚棋子 · 新局";
                BoardCanvas.IsHitTestVisible = true;
                RenderBoard(confirmedNewGameBoard, inferredSquares);
                if (selectedWindow != IntPtr.Zero && !ScreenTools.IsMinimized(selectedWindow))
                    timer.Start();
                SetStatus(WithSaveWarning(
                    resolvedNewGameOpeningLine is not null
                        ? "检测到稳定的新局并已沿合法开局着数恢复当前局面，已清理上一局状态并建立新节点。"
                        : inferredOpeningSquare >= 0
                            ? "检测到稳定的新局开局；一个非将帅棋子连续未识别，已按标准开局先验补全并用橙圈标记。"
                            : "检测到稳定的标准开局，已清理上一局状态并建立新的可信节点。",
                    saveWarning), timer.IsEnabled);
                Recommend((char[])confirmedNewGameBoard.Clone());
                return;
            }

            if (calibrationComparisonPending && manuallyConfirmedBoard is not null &&
                (occupancyConfirmed || legallyInferred))
            {
                if (board.SequenceEqual(manuallyConfirmedBoard))
                {
                    sideToMove = manuallyConfirmedSideToMove;
                    suppressHint = sideToMove != OurSide;
                }
                calibrationComparisonPending = false;
            }

            BoardCanvas.IsHitTestVisible = true;
            correctionBoard = null;
            correctionConflictSquares.Clear();
            suppressHint = false;
            RenderBoard(board, inferredSquares);
            if (lastBoard is null)
            {
                var hasTrustedInitialPosition =
                    manuallyConfirmedBoard is not null || LatestTrustedPositionNode is not null;
                if (!hasTrustedInitialPosition &&
                    !CanAutoConfirmInitialBoard(
                        board, inferredSquares, isExactStandardOpening))
                {
                    ShowInitialPositionAwaitingConfirmation(board);
                    return;
                }

                lastBoard = board;
                allowResync = false;
                var awaitingNewGameTurn = newGameAwaitingPosition;
                newGameAwaitingPosition = false;
                sideToMove = GetInitialSideToMove(
                    inferredSquares.Count > 0,
                    awaitingNewGameTurn,
                    isExactStandardOpening,
                    bottomIsBlack);
                suppressHint = sideToMove == 0;
                if (manuallyConfirmedBoard is null &&
                    CanAutoConfirmInitialBoard(board, inferredSquares, isExactStandardOpening))
                {
                    var saveWarning = RecordTrustedPositionNode(board, sideToMove);
                    CalibrationStatusText.Text = "已自动确认";
                    inferredSquares.Clear();
                    RenderBoard(board, inferredSquares);
                    PieceCountText.Text = $"{board.Count(piece => piece != '\0')} 枚棋子 · 首次自动确认";
                    SetStatus(WithSaveWarning(
                        sideToMove == 0
                            ? awaitingNewGameTurn
                                ? "新一局棋盘已识别并自动确认；若轮到己方，请点击“到我走”，否则等待对方行棋。"
                                : "首次获取的有效棋盘已自动确认。请点击“到我走”后开始推荐。"
                            : "局面已识别，首次可信局面已自动确认。",
                        saveWarning), true);
                }
                else if (inferredSquares.Count == 0 && XiangqiEngine.IsValidPosition(board))
                {
                    var saveWarning = RecordTrustedPositionNode(board, sideToMove);
                    CalibrationStatusText.Text = "已记录局面";
                    SetStatus(WithSaveWarning(
                        awaitingNewGameTurn
                            ? "新一局残局已识别并记录；若轮到己方，请点击“到我走”，否则等待对方行棋。"
                            : "棋盘连续识别稳定且符合规则，已记录为本局最新可信节点。",
                        saveWarning), true);
                }
                else
                    SetStatus(sideToMove == 0
                        ? "首帧含待校正位置，尚未建立可信基准；请先修正棋子并点击“完成校正”。"
                        : "局面已识别，首次可信局面已自动确认。", true);
                if (sideToMove == OurSide)
                    Recommend(board);
                return;
            }

            if (recoveredFromHistory)
            {
                InvalidateAnalysis();
                lastBoard = (char[])board.Clone();
                sideToMove = recoveredHistorySideToMove;
                allowResync = false;
                currentHint = null;
                suppressHint = sideToMove != OurSide;
                hintOverlay.Clear();
                correctionBoard = null;
                correctionConflictSquares.Clear();
                BoardCanvas.IsHitTestVisible = true;
                RenderBoard(board);
                var saveWarning = RecordTrustedPositionNode(board, sideToMove);
                CalibrationStatusText.Text = "已从历史同步";
                PieceCountText.Text = $"{board.Count(piece => piece != '\0')} 枚棋子 · 历史局面已同步";
                if (sideToMove == OurSide)
                {
                    SetStatus(WithSaveWarning(
                        "当前画面与唯一的历史可信局面及合法走法一致，已恢复同步并更新己方推荐。",
                        saveWarning), true);
                    Recommend((char[])board.Clone());
                }
                else if (sideToMove == -1)
                {
                    MoveText.Text = "等待对方行棋";
                    SetStatus(WithSaveWarning(
                        "当前画面与唯一的历史可信局面及合法走法一致，已恢复同步；当前轮到对方。",
                        saveWarning), true);
                }
                else
                {
                    MoveText.Text = "局面已同步 · 请选择轮到方";
                    SetStatus(WithSaveWarning(
                        "当前画面与唯一的历史可信局面一致，已恢复同步；无法从画面确认行棋方，请点击“到我走”继续。",
                        saveWarning), true);
                }
                return;
            }

            var trustedMovingSide = 0;
            if (manuallyConfirmedBoard is not null && !legallyInferred &&
                !board.SequenceEqual(manuallyConfirmedBoard) &&
                !XiangqiEngine.TryFindLegalMove(
                    manuallyConfirmedBoard, board, out trustedMovingSide, out _))
            {
                WaitForManualConfirmation(board);
                return;
            }

            if (!lastBoard.SequenceEqual(board))
            {
                if (manuallyConfirmedBoard is not null && verifiedMovingSide == 0 &&
                    board.SequenceEqual(manuallyConfirmedBoard))
                {
                    RestoreManuallyConfirmedBoard();
                    return;
                }

                ApplyPositionChange(lastBoard, board,
                    legallyInferred ? verifiedMovingSide :
                    manuallyConfirmedBoard is not null ? trustedMovingSide : null);
                if (inferredSquares.Count > 0 && !legallyInferred)
                {
                    InvalidateAnalysis();
                    sideToMove = 0;
                    suppressHint = true;
                    currentHint = null;
                    hintOverlay.Clear();
                    MoveText.Text = "待人工确认";
                    SetStatus("局面含未能用唯一合法走法验证的橙色位置；请核对棋盘并手动选择行棋方后再看建议。", true);
                }
            }
            else
            {
                allowResync = false;
                if (legallyInferred && verifiedMovingSide is (1 or -1) &&
                    sideToMove != -verifiedMovingSide)
                {
                    InvalidateAnalysis();
                    currentHint = null;
                    hintOverlay.Clear();
                    sideToMove = -verifiedMovingSide;
                    suppressHint = false;
                    if (sideToMove == OurSide)
                    {
                        SetStatus("已从可信棋盘推断出连续合法走子，正在恢复己方推荐…", true);
                        Recommend((char[])board.Clone());
                    }
                    else
                    {
                        MoveText.Text = "等待对方行棋";
                        SetStatus("已从可信棋盘推断出连续合法走子，当前轮到对方。", true);
                    }
                }
                if (sideToMove != OurSide)
                {
                    if (currentHint is not null || hintOverlay.IsShowingMove)
                    {
                        currentHint = null;
                        hintOverlay.Clear();
                        MoveText.Text = sideToMove == -1 ? "等待对方行棋" : "轮到方待确认";
                    }
                }
                else if (currentHint is null && !thinking)
                    Recommend(board);
                else if (inferredSquares.Count > 0)
                    SetStatus("局面与上一帧确认位置一致，橙色虚线圈标出由上一帧补全的棋子。", true);
                EnsureHintAnimation();
            }

            if (lastBoard is not null && correctionBoard is null &&
                inferredSquares.Count == 0 && correctionConflictSquares.Count == 0 &&
                XiangqiEngine.IsValidPosition(lastBoard))
            {
                if (ShowTerminalResultIfNeeded(lastBoard))
                {
                    var terminalSaveWarning = RecordTrustedPositionNode(lastBoard, sideToMove);
                    if (terminalSaveWarning is not null)
                        SetStatus(WithSaveWarning(StatusText.Text, terminalSaveWarning), true);
                    return;
                }
                var saveWarning = RecordTrustedPositionNode(lastBoard, sideToMove);
                if (saveWarning is not null)
                    SetStatus(WithSaveWarning(StatusText.Text, saveWarning), true);
            }
        }
        catch (WindowObscuredException ex)
        {
            boardScanDiagnostics.WriteThrottled(
                "scan-obscured", TimeSpan.FromSeconds(2), "scan-obscured",
                $"id={scanId} {ex.GetType().Name}: {ex.Message}");
            ResetObservationContinuity();
            ClearStaleHint();
            SetStatus(ex.Message, true);
        }
        catch (Exception ex)
        {
            boardScanDiagnostics.WriteThrottled(
                "scan-exception", TimeSpan.FromSeconds(2), "scan-exception",
                $"id={scanId} {ex.GetType().Name} HResult=0x{ex.HResult:X8}: {ex.Message}");
            ResetObservationContinuity();
            ClearStaleHint();
            SetStatus($"读取窗口失败：{ex.Message}", false);
        }
        finally
        {
            polling = false;
            currentScanWasIncremental = false;
            boardScanDiagnostics.WriteThrottled(
                "scan-end", TimeSpan.FromSeconds(10), "scan-end",
                $"id={scanId} elapsedMs={(DateTime.UtcNow - boardScanStartedAt).TotalMilliseconds:0}");
            ReportBoardDiagnosticsFailure();
            if (restoreHintAfterCapture)
            {
                try
                {
                    EnsureHintAnimation();
                }
                catch (Exception ex)
                {
                    ClearStaleHint();
                    SetStatus($"恢复推荐动画失败：{ex.Message}", false);
                }
            }
        }
    }

    private void ReportBoardDiagnosticsFailure()
    {
        if (boardScanDiagnostics.TakeWriteFailure() is { } failure)
            SetStatus($"无法写入本地识别诊断日志：{failure}", timer.IsEnabled);
    }

    private BoardReadResult CaptureAndReadBoard(
        IntPtr handle,
        Rect clientBounds,
        Rect relative,
        bool autoLocate,
        bool tryVisibleCapture,
        char[]? trustedBaseline,
        bool? bottomSideIsBlackOverride,
        bool allowOrientationInference,
        IntPtr hintOverlayHandle,
        BoardVision visionSnapshot,
        Action hideHintForVisibleCapture,
        Action restoreHintAfterVisibleCapture,
        Action<string> captureDiagnostic,
        long scanId)
    {
        BitmapSource? fullClientArea = null;
        if (autoLocate)
        {
            var foregroundCapture = ScreenTools.IsForegroundWindow(handle);
            fullClientArea = ScreenTools.CaptureClientArea(
                handle, ignoredWindow: hintOverlayHandle,
                beforeVisibleCapture: hideHintForVisibleCapture,
                afterVisibleCapture: restoreHintAfterVisibleCapture,
                captureDiagnostic: captureDiagnostic);
            var detected = BoardVision.FindBoardArea(fullClientArea);
            captureDiagnostic(
                $"board-area-first result={(detected.HasValue ? "found" : "none")} " +
                $"image={fullClientArea.PixelWidth}x{fullClientArea.PixelHeight}");
            if (detected is null && tryVisibleCapture && !foregroundCapture)
            {
                fullClientArea = ScreenTools.CaptureVisibleClientArea(
                    handle, hintOverlayHandle, beforeVisibleCapture: hideHintForVisibleCapture,
                    afterVisibleCapture: restoreHintAfterVisibleCapture,
                    captureDiagnostic: captureDiagnostic);
                detected = BoardVision.FindBoardArea(fullClientArea);
                captureDiagnostic(
                    $"board-area-visible result={(detected.HasValue ? "found" : "none")} " +
                    $"image={fullClientArea.PixelWidth}x{fullClientArea.PixelHeight}");
            }
            if (detected is null)
                return new BoardReadResult(
                    null, null, null, null, 0, Array.Empty<int>(), Array.Empty<bool>(), null, false,
                    false, new Dictionary<int, Dictionary<char, double>>(),
                    trustedBaseline is null ? "全盘识别" : "增量识别");

            relative = new Rect(
                detected.Value.Left / fullClientArea.PixelWidth,
                detected.Value.Top / fullClientArea.PixelHeight,
                detected.Value.Width / fullClientArea.PixelWidth,
                detected.Value.Height / fullClientArea.PixelHeight);
            if (ScreenTools.IsObscured(handle, relative, hintOverlayHandle))
                throw new WindowObscuredException(
                    "自动定位到的棋盘区域被其他窗口遮挡；已保留可信局面并等待遮挡移开。");
        }

        var area = ScreenTools.ToScreenArea(relative, clientBounds);
        var image = fullClientArea is null
            ? ScreenTools.CaptureClientArea(
                handle, relative, hintOverlayHandle,
                beforeVisibleCapture: hideHintForVisibleCapture,
                afterVisibleCapture: restoreHintAfterVisibleCapture,
                captureDiagnostic: captureDiagnostic)
            : Crop(fullClientArea, relative);
        var board = visionSnapshot.Read(
            image, out var pieces, out var grid, out _, out var uncertainSquares,
            out var occupiedSquares, out var bottomSideIsBlack, out var pieceScores,
            out var sideOrientationIsReliable, trustedBaseline, bottomSideIsBlackOverride,
            allowOrientationInference);
        var recognitionMode = trustedBaseline is not { Length: 90 } ||
                              !XiangqiEngine.IsValidPosition(trustedBaseline)
            ? "全盘识别"
            : "增量识别";
        captureDiagnostic(
            $"board-read scan={scanId} image={image.PixelWidth}x{image.PixelHeight} " +
            $"pieces={pieces} uncertain={uncertainSquares.Length} " +
            $"orientationReliable={sideOrientationIsReliable} " +
            $"recognitionMode={recognitionMode} " +
            $"occupied={occupiedSquares.Count(occupied => occupied)}");
        return new BoardReadResult(
            autoLocate ? relative : null, area, image, board, pieces, uncertainSquares,
            occupiedSquares, grid, bottomSideIsBlack, sideOrientationIsReliable, pieceScores,
            recognitionMode);
    }

    private static string CreateOpeningCandidateSignature(BoardReadResult result)
    {
        var boardSignature = result.Board is null ? "" : new string(result.Board);
        var occupancySignature = new string(
            result.OccupiedSquares.Select(occupied => occupied ? '1' : '0').ToArray());
        var uncertaintySignature = string.Join(
            ",", result.UncertainSquares.OrderBy(square => square));
        var scoreSignature = string.Join(
            ";",
            result.UncertainSquares
                .OrderBy(square => square)
                .Where(square => result.PieceScores.ContainsKey(square))
                .SelectMany(square => result.PieceScores[square]
                    .OrderBy(score => score.Key)
                    .Select(score =>
                        $"{square}:{score.Key}:{score.Value.ToString("F3", CultureInfo.InvariantCulture)}")));
        return $"{result.BottomSideIsBlack}:{result.SideOrientationIsReliable}|" +
               $"{boardSignature}|{occupancySignature}|{uncertaintySignature}|{scoreSignature}";
    }

    private static BoardReadResult ReclassifyOpeningCandidate(
        BoardReadResult current,
        BoardVision visionSnapshot)
    {
        if (current.Image is null)
            return current;

        var board = visionSnapshot.Read(
            current.Image,
            out var pieces,
            out var grid,
            out _,
            out var uncertainSquares,
            out var occupiedSquares,
            out var bottomSideIsBlack,
            out var pieceScores,
            out var sideOrientationIsReliable,
            trustedBaseline: null,
            bottomSideIsBlackOverride: null,
            allowOrientationInference: true);
        return current with
        {
            Board = board,
            PieceCount = pieces,
            UncertainSquares = uncertainSquares,
            OccupiedSquares = occupiedSquares,
            Grid = grid,
            BottomSideIsBlack = bottomSideIsBlack,
            SideOrientationIsReliable = sideOrientationIsReliable,
            PieceScores = pieceScores,
            RecognitionMode = "新局候选规则校验"
        };
    }

    private static bool NearlyEqual(Rect first, Rect second, double tolerance) =>
        Math.Abs(first.Left - second.Left) <= tolerance &&
        Math.Abs(first.Top - second.Top) <= tolerance &&
        Math.Abs(first.Width - second.Width) <= tolerance &&
        Math.Abs(first.Height - second.Height) <= tolerance;

    private void ClearStaleHint()
    {
        if (!suppressHint || currentHint is not null)
            InvalidateAnalysis();
        currentHint = null;
        suppressHint = true;
        hintOverlay.Clear();
        MoveText.Text = "局面校验中…";
    }

    internal static bool MatchesReliableSquares(
        char[] previous,
        char[] observed,
        IReadOnlySet<int> uncertainSquares)
    {
        if (uncertainSquares.Count == 0)
            return false;
        for (var square = 0; square < previous.Length; square++)
        {
            if ((previous[square] == '\0') != (observed[square] == '\0'))
                return false;
            if (!uncertainSquares.Contains(square) && previous[square] != observed[square])
                return false;
        }
        return true;
    }

    private bool TryTrackFromTrustedHistory(
        char[] observedBoard,
        bool[] occupiedSquares,
        IReadOnlySet<int> uncertainSquares,
        out char[] recoveredPosition,
        out int recoveredSideToMove,
        bool allowMultiPlyRecovery = true)
    {
        recoveredPosition = Array.Empty<char>();
        recoveredSideToMove = 0;
        if (observedBoard.Length != 90 || occupiedSquares.Length != 90 ||
            trustedPositionNodes.Count == 0)
            return false;

        TrustedPositionNode? exactMatch = null;
        var latestTrustedBoard = LatestTrustedPositionNode?.Board;
        if (latestTrustedBoard is null)
            return false;

        foreach (var node in trustedPositionNodes)
        {
            if (XiangqiEngine.HasStrongVisualPositionConflict(
                    node.Board, observedBoard, uncertainSquares, latestObservedPieceScores))
                continue;

            var matches = true;
            for (var square = 0; square < node.Board.Length; square++)
            {
                if ((node.Board[square] != '\0') != occupiedSquares[square] ||
                    node.Board[square] != latestTrustedBoard[square] &&
                    !uncertainSquares.Contains(square) &&
                    node.Board[square] != observedBoard[square])
                {
                    matches = false;
                    break;
                }
            }
            if (!matches) continue;

            if (exactMatch is not null &&
                (exactMatch.SideToMove != node.SideToMove ||
                 !exactMatch.Board.SequenceEqual(node.Board)))
                return false;
            if (exactMatch is null || node.Version > exactMatch.Version)
                exactMatch = node;
        }

        if (exactMatch is not null)
        {
            recoveredPosition = (char[])exactMatch.Board.Clone();
            recoveredSideToMove = exactMatch.SideToMove;
            return true;
        }

        char[]? singlePlyPosition = null;
        var singlePlySideToMove = 0;
        var ambiguousSinglePly = false;
        for (var index = trustedPositionNodes.Count - 1; index >= 0; index--)
        {
            var node = trustedPositionNodes[index];
            if (!XiangqiEngine.TryTrackTrustedSinglePlyFromObservation(
                    node.Board, observedBoard, occupiedSquares, uncertainSquares,
                    node.SideToMove, latestObservedPieceScores, out var hasMatchingMove,
                    out var candidate, out var movingSide, out _) ||
                movingSide is not (1 or -1))
            {
                ambiguousSinglePly |= hasMatchingMove;
                continue;
            }

            var candidateSideToMove = -movingSide;
            if (singlePlyPosition is not null &&
                (singlePlySideToMove != candidateSideToMove ||
                 !singlePlyPosition.SequenceEqual(candidate)))
            {
                ambiguousSinglePly = true;
                break;
            }

            singlePlyPosition = candidate;
            singlePlySideToMove = candidateSideToMove;
        }

        if (ambiguousSinglePly)
            return false;
        if (singlePlyPosition is not null)
        {
            recoveredPosition = singlePlyPosition;
            recoveredSideToMove = singlePlySideToMove;
            return true;
        }
        if (!allowMultiPlyRecovery)
            return false;

        char[]? bestPosition = null;
        var bestSideToMove = 0;
        var candidates = new List<(TrustedPositionNode Node, int Index, int OccupancyMismatches)>();
        for (var index = 0; index < trustedPositionNodes.Count - 1; index++)
        {
            var node = trustedPositionNodes[index];
            var occupancyMismatches = 0;
            for (var square = 0; square < node.Board.Length; square++)
                if ((node.Board[square] != '\0') != occupiedSquares[square])
                    occupancyMismatches++;
            candidates.Add((node, index, occupancyMismatches));
        }
        foreach (var (node, _, _) in candidates
                     .OrderBy(candidate => candidate.OccupancyMismatches)
                     .ThenByDescending(candidate => candidate.Index)
                     .Take(MaximumHistoryRecoveryCandidates))
        {
            if (!XiangqiEngine.TryTrackPositionFromObservation(
                    node.Board, observedBoard, occupiedSquares,
                    out var candidate, out var movingSide, out _,
                    uncertainSquares, node.SideToMove, true, latestObservedPieceScores))
                continue;

            var observationMatches = true;
            for (var square = 0; square < candidate.Length; square++)
            {
                if ((candidate[square] != '\0') != occupiedSquares[square] ||
                    candidate[square] != node.Board[square] &&
                    !uncertainSquares.Contains(square) &&
                    candidate[square] != observedBoard[square])
                {
                    observationMatches = false;
                    break;
                }
            }
            if (!observationMatches) continue;

            var candidateSideToMove = movingSide is 1 or -1
                ? -movingSide
                : node.SideToMove;
            if (bestPosition is not null &&
                (bestSideToMove != candidateSideToMove ||
                 !bestPosition.SequenceEqual(candidate)))
                return false;

            bestPosition = candidate;
            bestSideToMove = candidateSideToMove;
        }

        if (bestPosition is null)
            return false;
        recoveredPosition = bestPosition;
        recoveredSideToMove = bestSideToMove;
        return true;
    }

    internal static HashSet<int> FindPositionConflictSquares(
        char[] trustedPosition,
        bool[] occupiedSquares)
    {
        if (trustedPosition.Length != 90 || occupiedSquares.Length != 90)
            throw new ArgumentException("Conflict detection requires two 90-square positions.");

        var conflicts = new HashSet<int>();
        var removedSquares = new List<int>();
        for (var square = 0; square < trustedPosition.Length; square++)
        {
            var wasOccupied = trustedPosition[square] != '\0';
            var isOccupied = occupiedSquares[square];
            if (wasOccupied != isOccupied)
                conflicts.Add(square);
            if (wasOccupied && !isOccupied)
                removedSquares.Add(square);
        }

        if (removedSquares.Count > 0 && XiangqiEngine.IsValidPosition(trustedPosition))
        {
            foreach (var side in new[] { 1, -1 })
            foreach (var move in XiangqiEngine.LegalMoves(trustedPosition, side))
                if (removedSquares.Contains(move.From) && trustedPosition[move.To] != '\0' &&
                    occupiedSquares[move.To])
                    conflicts.Add(move.To);
        }

        return conflicts;
    }

    internal static HashSet<int> FindStaleCaptureSquares(
        char[] trustedPosition,
        char[] observedPosition,
        bool[] occupiedSquares)
    {
        if (trustedPosition.Length != 90 || observedPosition.Length != 90 ||
            occupiedSquares.Length != 90)
            throw new ArgumentException("Capture detection requires two 90-square positions and occupancy.");

        var staleCaptures = new HashSet<int>();
        foreach (var square in FindPositionConflictSquares(trustedPosition, occupiedSquares))
            if (trustedPosition[square] != '\0' &&
                occupiedSquares[square] &&
                observedPosition[square] != '\0' &&
                char.IsUpper(observedPosition[square]) == char.IsUpper(trustedPosition[square]))
                staleCaptures.Add(square);
        return staleCaptures;
    }

    internal static char[] BuildClosestObservationPreview(
        char[] trustedPosition,
        char[] observedPosition,
        bool[] occupiedSquares,
        IReadOnlySet<int> uncertainSquares)
    {
        if (trustedPosition.Length != 90 || observedPosition.Length != 90 ||
            occupiedSquares.Length != 90)
            throw new ArgumentException("A recovery preview requires two 90-square positions and occupancy.");

        var preview = (char[])trustedPosition.Clone();
        var possibleCaptureSquares = FindPositionConflictSquares(trustedPosition, occupiedSquares);
        for (var square = 0; square < preview.Length; square++)
        {
            var wasOccupied = trustedPosition[square] != '\0';
            var isOccupied = occupiedSquares[square];
            if (wasOccupied == isOccupied)
                continue;
            if (!isOccupied)
            {
                preview[square] = '\0';
                continue;
            }

            if (!uncertainSquares.Contains(square) && observedPosition[square] != '\0')
                preview[square] = observedPosition[square];
        }

        for (var square = 0; square < preview.Length; square++)
        {
            if (trustedPosition[square] == '\0' || !occupiedSquares[square] ||
                uncertainSquares.Contains(square) || observedPosition[square] == '\0' ||
                observedPosition[square] == trustedPosition[square])
                continue;

            var staleCaptureIdentity = possibleCaptureSquares.Contains(square) &&
                char.IsUpper(observedPosition[square]) == char.IsUpper(trustedPosition[square]);
            if (!staleCaptureIdentity)
                preview[square] = observedPosition[square];
        }

        return preview;
    }

    private void ShowPendingPosition(bool newGameCandidate = false)
    {
        timer.Interval = TimeSpan.FromMilliseconds(PendingPollingIntervalMilliseconds);
        BoardCanvas.IsHitTestVisible = false;
        if (newGameCandidate)
            CalibrationStatusText.Text = "新局候选";
        correctionBoard = null;
        correctionConflictSquares.Clear();
        inferredSquares.Clear();
        if (currentHint is not null || thinking || hintOverlay.IsShowingMove)
        {
            InvalidateAnalysis();
            currentHint = null;
            hintOverlay.Clear();
        }
        MoveText.Text = newGameCandidate
            ? "新局候选 · 等待稳定"
            : "局面变化 · 等待稳定";
        var stableBoard = lastBoard ?? new char[90];
        RenderBoard(stableBoard, inferredSquares);
        PieceCountText.Text = newGameCandidate
            ? "正在确认三着内的新局局面…"
            : lastBoard is null
                ? "正在确认棋盘稳定…"
                : $"{lastBoard.Count(piece => piece != '\0')} 枚棋子 · 等待新局面稳定";
        SetStatus(
            newGameCandidate
                ? "检测到可由三着内合法开局路径恢复的新局候选；确认稳定后重置上一局状态。"
                : "检测到局面变化；连续稳定前先保留上次确认棋盘。",
            true);
    }

    private void WaitForCaptureVisualConfirmation()
    {
        captureVisualConfirmationFrames++;
        if (captureVisualConfirmationFrames >= AutomaticRecoveryManualFallbackFrames &&
            (LatestTrustedPositionNode?.Board ?? manuallyConfirmedBoard ?? lastBoard) is { } trustedBoard &&
            latestObservedBoard is not null && latestObservedOccupancy is not null &&
            XiangqiEngine.IsValidPosition(trustedBoard))
        {
            var uncertainSquares = latestObservedUncertainSquares.ToHashSet();
            var preview = BuildClosestObservationPreview(
                trustedBoard, latestObservedBoard, latestObservedOccupancy, uncertainSquares);
            var conflicts = FindPositionConflictSquares(trustedBoard, latestObservedOccupancy);
            for (var square = 0; square < preview.Length; square++)
                if (preview[square] != trustedBoard[square])
                    conflicts.Add(square);

            captureVisualConfirmationFrames = 0;
            automaticRecoveryPending = false;
            automaticRecoveryUnresolvedFrames = 0;
            PauseAnalysisForUnreliableObservation();
            correctionBoard = preview;
            correctionConflictSquares.Clear();
            correctionConflictSquares.UnionWith(conflicts);
            inferredSquares.Clear();
            inferredSquares.UnionWith(uncertainSquares);
            manualCorrectionCount = 0;
            BoardCanvas.IsHitTestVisible = true;
            CalibrationStatusText.Text = "吃子待核对";
            PieceCountText.Text =
                $"{preview.Count(piece => piece != '\0')} 枚棋子 · 吃子目标待确认";
            MoveText.Text = "吃子待手动核对";
            RenderBoard(preview, inferredSquares, correctionConflictSquares);
            SetStatus(
                $"连续 {AutomaticRecoveryManualFallbackFrames} 次复扫仍无法确认吃子落点；橙框位置可手动修正。修改后点击“完成校正”继续，可信棋盘仍保留。",
                true);
            return;
        }

        pendingBoard = null;
        pendingCount = 0;
        ShowPendingPosition();
        PieceCountText.Text = lastBoard is null
            ? "正在确认吃子后的棋盘…"
            : $"{lastBoard.Count(piece => piece != '\0')} 枚棋子 · 等待吃子确认";
        MoveText.Text = "等待吃子落点";
        SetStatus("检测到快速吃子，但目标格尚无足够清晰的落子证据。先保留上次可信棋盘并快速复扫；识别到新棋子后会自动更新，无需手动改格。",
            true);
    }

    private bool? GetBottomSideOverride(char[]? baselineSnapshot)
    {
        return baselineSnapshot is not null || lastBoard is not null ||
               manuallyConfirmedBoard is not null || LatestTrustedPositionNode is not null
            ? bottomIsBlack
            : null;
    }

    private bool ShouldAllowOrientationInference()
    {
        var trustedBoard = LatestTrustedPositionNode?.Board ??
                           manuallyConfirmedBoard ??
                           lastBoard;
        return trustedBoard is null ||
               !OpeningPositionDetector.MatchesExactOpeningOccupancy(
                   trustedBoard.Select(piece => piece != '\0').ToArray());
    }

    internal static bool ShouldReclassifyPotentialOpeningLine(
        bool isPotentialOpeningLine,
        bool followsTrustedEarlyGameLine) =>
        isPotentialOpeningLine &&
        !followsTrustedEarlyGameLine;

    internal static bool CanReuseOpeningCandidateIdentity(
        bool sideOrientationIsReliable,
        bool candidateSignatureMatchesVerified) =>
        sideOrientationIsReliable && candidateSignatureMatchesVerified;

    internal bool TryUseTrustedOrientationAfterAmbiguousResync(
        bool orientationIsReliable,
        char[]? trustedBoard,
        bool? trustedBottomSideIsBlack,
        bool detectedBottomSideIsBlack,
        bool[] occupiedSquares)
    {
        if (!allowResync || orientationIsReliable ||
            trustedBoard is not { Length: 90 } ||
            trustedBottomSideIsBlack is not bool trustedOrientation ||
            detectedBottomSideIsBlack != trustedOrientation ||
            occupiedSquares.Length != 90)
            return false;

        if (OpeningPositionDetector.MatchesExactOpeningOccupancy(occupiedSquares))
            return false;

        allowResync = false;
        return true;
    }

    internal static bool TryRecoverSingleMoveWithTrustedOrientation(
        char[] trustedPosition,
        bool trustedBottomSideIsBlack,
        bool detectedBottomSideIsBlack,
        char[] observedPosition,
        bool[] occupiedSquares,
        IReadOnlySet<int> uncertainSquares,
        int expectedFirstSide,
        IReadOnlyDictionary<int, Dictionary<char, double>>? pieceScores,
        out char[] recoveredPosition,
        out int movingSide,
        out ChessMove move)
    {
        recoveredPosition = Array.Empty<char>();
        movingSide = 0;
        move = default;
        if (trustedBottomSideIsBlack != detectedBottomSideIsBlack ||
            !XiangqiEngine.IsValidPosition(trustedPosition) ||
            observedPosition.Length != 90 ||
            occupiedSquares.Length != 90 ||
            expectedFirstSide is not (0 or 1 or -1) ||
            Enumerable.Range(0, trustedPosition.Length)
                .All(square => (trustedPosition[square] != '\0') == occupiedSquares[square]))
            return false;

        return XiangqiEngine.TryTrackTrustedSinglePlyFromObservation(
                trustedPosition,
                observedPosition,
                occupiedSquares,
                uncertainSquares,
                expectedFirstSide,
                pieceScores,
                out var hasMatchingMove,
                out recoveredPosition,
                out movingSide,
                out move) &&
            hasMatchingMove &&
            movingSide is 1 or -1 &&
            !recoveredPosition.AsSpan().SequenceEqual(trustedPosition);
    }

    private void AdoptObservedOrientationForUntrustedBoard(bool detectedBottomSideIsBlack)
    {
        if (lastBoard is null && LatestTrustedPositionNode is null &&
            manuallyConfirmedBoard is null && !manualCorrectionActive)
            bottomIsBlack = detectedBottomSideIsBlack;
    }

    private void ShowOrientationUncertainBoard(char[]? trustedBoard, bool[] observedOccupancy)
    {
        ClearLatestObservation();
        UpdateRecognitionSummary();
        inferredSquares.Clear();
        correctionConflictSquares.Clear();
        pendingBoard = null;
        pendingCount = 0;
        correctionBoard = null;

        if (trustedBoard is null)
        {
            ClearStaleHint();
            BoardCanvas.IsHitTestVisible = false;
            RenderBoard(new char[90]);
            PieceCountText.Text = "红黑方待确认";
            MoveText.Text = "等待颜色证据";
            SetStatus(
                "识别受阻：红黑方向证据不足，暂无可信校正可沿用；请等待清晰画面。",
                true);
            return;
        }

        var conflicts = FindPositionConflictSquares(trustedBoard, observedOccupancy);
        correctionConflictSquares.UnionWith(conflicts);
        BoardCanvas.IsHitTestVisible = true;
        if (conflicts.Count == 0)
        {
            latestObservationAt = DateTime.UtcNow;
            latestRecognitionMode = "可信校正占位匹配";
            UpdateRecognitionSummary();
            RenderBoard(trustedBoard, inferredSquares);
            PieceCountText.Text =
                $"{trustedBoard.Count(piece => piece != '\0')} 枚棋子 · 占位与校正一致";
            if (sideToMove == 0)
                SetStatus(
                    "棋盘占位与已确认校正完全一致；颜色方向证据暂弱，但没有棋盘变化，继续沿用可信局面。请确认轮到方后继续。",
                    true);
            return;
        }

        ClearStaleHint();
        RenderBoard(trustedBoard, inferredSquares, correctionConflictSquares);
        PieceCountText.Text =
            $"{trustedBoard.Count(piece => piece != '\0')} 枚棋子 · 红黑方待确认 · {conflicts.Count} 处变化";
        MoveText.Text = "等待红黑方确认";
        SetStatus(
            $"颜色方向证据冲突（{conflicts.Count} 格）；沿用最近校正，等待确认。",
            true);
    }

    private bool IsPositionStable(
        char[] board,
        int requiredStableFrames = RequiredStableFrames)
    {
        if (pendingBoard is not null && pendingBoard.SequenceEqual(board))
        {
            if (pendingCount < requiredStableFrames)
                pendingCount++;
        }
        else
        {
            pendingBoard = (char[])board.Clone();
            pendingCount = 1;
        }
        var stable = pendingCount >= requiredStableFrames;
        if (stable)
            SetPollingIntervalForSide();
        return stable;
    }

    private void ShowInitialPositionAwaitingConfirmation(char[] board)
    {
        correctionBoard = (char[])board.Clone();
        pendingBoard = null;
        pendingCount = 0;
        BoardCanvas.IsHitTestVisible = true;
        suppressHint = true;
        InvalidateAnalysis();
        currentHint = null;
        hintOverlay.Clear();
        CalibrationStatusText.Text = "识别待核对";
        PieceCountText.Text =
            $"{board.Count(piece => piece != '\0')} 枚棋子 · 首次局面待确认";
        MoveText.Text = "请核对局面";
        RenderBoard(board, inferredSquares);
        SetStatus(
            "当前画面不是精确标准开局，且没有上次可信棋盘可验证连续走子；合法性不能证明识别正确。请核对棋盘并点击“完成校正”建立可信基准。",
            true);
    }

    internal static bool MatchesStartingOccupancy(bool[] occupiedSquares) =>
        OpeningPositionDetector.MatchesStartingOccupancy(occupiedSquares);

    internal static bool MatchesExactStartingOccupancy(bool[] occupiedSquares) =>
        OpeningPositionDetector.MatchesExactOpeningOccupancy(occupiedSquares);

    internal static int GetOpeningSideToMove(bool bottomSideIsBlack) =>
        bottomSideIsBlack ? -1 : 1;

    internal static int GetInitialSideToMove(
        bool hasUncertainSquares,
        bool awaitingNewGameTurn,
        bool isStandardOpening,
        bool bottomSideIsBlack) =>
        hasUncertainSquares || awaitingNewGameTurn
            ? 0
            : isStandardOpening
                ? GetOpeningSideToMove(bottomSideIsBlack)
                : 0;

    private bool IsNewGameOpening(char[] startingPosition, bool[] occupiedSquares)
    {
        return HasPreviousGameState(startingPosition) &&
               OpeningPositionDetector.MatchesExactOpeningOccupancy(occupiedSquares);
    }

    private bool IsPossibleNewGameOpening(char[] startingPosition, bool[] occupiedSquares) =>
        HasPreviousGameState(startingPosition) &&
        (OpeningPositionDetector.MatchesOpeningOccupancy(occupiedSquares) ||
         OpeningPositionDetector.IsPotentialOpeningLineOccupancy(occupiedSquares));

    internal static bool TryInferSingleMissingOpeningPiece(
        char[] observedBoard,
        bool[] occupiedSquares,
        IReadOnlyCollection<int> uncertainSquares,
        out int missingSquare)
    {
        missingSquare = -1;
        if (observedBoard.Length != 90 ||
            !OpeningPositionDetector.TryFindSingleMissingOpeningPiece(
                occupiedSquares, out missingSquare) ||
            uncertainSquares.Count != 1 ||
            !uncertainSquares.Contains(missingSquare))
            return false;

        var expectedBoard = XiangqiEngine.StartingPosition();
        expectedBoard[missingSquare] = '\0';
        return observedBoard.AsSpan().SequenceEqual(expectedBoard);
    }

    private bool HasPreviousGameState(char[] startingPosition) =>
        newGameAwaitingPosition ||
        (lastBoard is not null && !lastBoard.SequenceEqual(startingPosition)) ||
        (LatestTrustedPositionNode is { } trustedNode &&
         !trustedNode.Board.SequenceEqual(startingPosition)) ||
        trustedPositionNodes.Count > 1 ||
        terminalBoard is not null ||
        (manuallyConfirmedBoard is not null &&
         !manuallyConfirmedBoard.SequenceEqual(startingPosition));

    private static BitmapSource Crop(BitmapSource source, Rect relativeArea)
    {
        var left = Math.Clamp((int)Math.Round(relativeArea.Left * source.PixelWidth), 0, source.PixelWidth - 1);
        var top = Math.Clamp((int)Math.Round(relativeArea.Top * source.PixelHeight), 0, source.PixelHeight - 1);
        var width = Math.Clamp((int)Math.Round(relativeArea.Width * source.PixelWidth), 1, source.PixelWidth - left);
        var height = Math.Clamp((int)Math.Round(relativeArea.Height * source.PixelHeight), 1, source.PixelHeight - top);
        var crop = new CroppedBitmap(source, new Int32Rect(left, top, width, height));
        crop.Freeze();
        return crop;
    }

    private static Rect GetScreenGrid(Rect area, BitmapSource image, Rect? detectedGrid)
    {
        if (detectedGrid is Rect grid)
        {
            var scaleX = area.Width / image.PixelWidth;
            var scaleY = area.Height / image.PixelHeight;
            return new Rect(
                area.Left + grid.Left * scaleX,
                area.Top + grid.Top * scaleY,
                grid.Width * scaleX,
                grid.Height * scaleY);
        }

        const double margin = 0.36;
        return new Rect(
            area.Left + area.Width * margin / (8 + 2 * margin),
            area.Top + area.Height * margin / (9 + 2 * margin),
            area.Width * 8 / (8 + 2 * margin),
            area.Height * 9 / (9 + 2 * margin));
    }

    private void ApplyPositionChange(char[] previous, char[] current, int? verifiedMovingSide = null)
    {
        var hasSingleMove = XiangqiEngine.TryFindLegalMove(previous, current, out var movingSide, out _);
        if (!hasSingleMove && verifiedMovingSide is not (1 or -1))
        {
            var latestTrustedNode = LatestTrustedPositionNode;
            if (!manualEdits.Any(value => value) &&
                (latestTrustedNode?.Board ?? manuallyConfirmedBoard) is { } trustedBoard &&
                XiangqiEngine.IsValidPosition(trustedBoard))
            {
                manuallyConfirmedBoard = (char[])trustedBoard.Clone();
                manuallyConfirmedSideToMove = latestTrustedNode?.SideToMove ??
                    (manuallyConfirmedSideToMove == 0 ? sideToMove : manuallyConfirmedSideToMove);
                manuallyConfirmedPositionIsRuleInvalid = false;
                lastBoard = (char[])trustedBoard.Clone();
                BeginAutomaticRecovery();
                expeditePolling = true;
                positionRecoveryDiagnostic = "检测到多步变化，正在用视觉证据和合法走法自动恢复";
                ShowTrustedPositionAwaitingReliableObservation(current);
                return;
            }

            var wasResyncRequested = allowResync;
            allowResync = false;
            InvalidateAnalysis();
            var changedSquares = new HashSet<int>();
            for (var square = 0; square < current.Length; square++)
                if (previous[square] != current[square])
                    changedSquares.Add(square);
            correctionConflictSquares.Clear();
            correctionConflictSquares.UnionWith(changedSquares);
            correctionBoard = (char[])current.Clone();
            lastBoard = current;
            currentHint = null;
            suppressHint = true;
            sideToMove = 0;
            hintOverlay.Clear();
            RenderBoard(current, inferredSquares, correctionConflictSquares);
            SetStatus(wasResyncRequested
                ? "局面已重新同步；橙色方框标出待核对的变化格，无法推断轮到方，请点击“到我走”后继续。"
                : "检测到多步或无法验证的变化，已同步棋盘；橙色方框标出变化格，请点击“到我走”后继续。", true);
            MoveText.Text = "局面已同步 · 请选择轮到方";
            return;
        }

        if (!hasSingleMove)
            movingSide = verifiedMovingSide!.Value;
        if (inferredNewGameOpeningSquare is int inferredSquare &&
            previous[inferredSquare] != current[inferredSquare])
        {
            inferredNewGameOpeningSquare = null;
            inferredSquares.Remove(inferredSquare);
        }
        allowResync = false;
        InvalidateAnalysis();
        recommendationFailureBoard = null;
        recommendationFailureSideToMove = 0;
        lastBoard = current;
        currentHint = null;
        suppressHint = false;
        hintOverlay.Clear();
        sideToMove = -movingSide;
        SetPollingIntervalForSide();
        if (ShowTerminalResultIfNeeded(current))
            return;
        if (sideToMove == OurSide)
        {
            SetStatus("识别到对方合法走子，正在计算己方推荐…", true);
            Recommend(current);
        }
        else
        {
            SetStatus("识别到己方合法走子，等待对方行棋…", true);
            MoveText.Text = "等待对方行棋";
        }
    }

    private void Recommend(char[] position)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(() => Recommend(position)));
            return;
        }
        _ = RecommendAsync(position);
    }

    private async Task RecommendAsync(char[] position)
    {
        try
        {
            await RecommendCoreAsync(position);
        }
        catch (Exception ex)
        {
            thinking = false;
            ReportAnalysisFailure(ex, position, sideToMove);
        }
    }

    private async Task RecommendCoreAsync(char[] position)
    {
        if (thinking || sideToMove != OurSide || suppressHint || minimizedPaused || manualPaused ||
            correctionBoard is not null || automaticRecoveryPending || manualCorrectionActive)
            return;
        if (lastBoard is not null && pendingBoard is not null &&
            !pendingBoard.SequenceEqual(lastBoard))
            return;
        if (recommendationFailureSideToMove == sideToMove &&
            recommendationFailureBoard is not null &&
            recommendationFailureBoard.SequenceEqual(position))
            return;
        var positionError = XiangqiEngine.GetPositionTurnValidationError(position, sideToMove);
        if (positionError is not null)
        {
            ReportPositionAnalysisFailure(position, sideToMove, positionError);
            return;
        }
        if (ShowTerminalResultIfNeeded(position))
            return;
        thinking = true;
        var revision = analysisRevision;
        var snapshot = (char[])position.Clone();
        var searchLimits = XiangqiEngine.GetAdaptiveSearchLimits(
            snapshot,
            OurSide,
            thinkingTimeSeconds);
        var enginePath = pikafishExecutablePath;
        var positionHistory = CreatePikafishPositionHistory(
            snapshot, OurSide, trustedPositionNodes);
        var searchHistory = CreateXiangqiSearchHistory(positionHistory);
        var cancellation = new CancellationTokenSource();
        recommendationCancellation = cancellation;
        var finalRecommendationReceived = false;
        var progress = new Progress<RecommendationResult>(candidate =>
        {
            if (!finalRecommendationReceived &&
                !cancellation.IsCancellationRequested &&
                ReferenceEquals(recommendationCancellation, cancellation))
                ShowProvisionalRecommendation(snapshot, candidate, revision);
        });
        currentHint = null;
        hintOverlay.Clear();
        MoveText.Text = "正在计算推荐…";
        UpdateWinningChance($"cp {XiangqiEngine.EvaluatePosition(snapshot, OurSide)}");
        SetStatus("已识别轮到己方，正在分析局面并刷新推荐…", true);
        try
        {
            var recommendation = await Task.Run(
                () => CalculateRecommendationAsync(
                    snapshot, enginePath, cancellation.Token, progress,
                    positionHistory, searchHistory, searchLimits),
                cancellation.Token);
            finalRecommendationReceived = true;
            if (revision != analysisRevision || sideToMove != OurSide || suppressHint || minimizedPaused ||
                lastBoard is null || !lastBoard.SequenceEqual(snapshot))
                return;
            var move = recommendation.Move;
            if (move is null)
            {
                MarkRecommendationFailure(snapshot, sideToMove);
                currentHint = null;
                hintOverlay.Clear();
                MoveText.Text = "无合法走法";
                SetStatus("没有己方合法走法，请确认识别结果和轮到方。", timer.IsEnabled);
                return;
            }

            var target = snapshot[move.Value.To];
            if (!PieceBelongsToSide(snapshot[move.Value.From], OurSide) ||
                (target != '\0' && PieceBelongsToSide(target, OurSide)) ||
                !XiangqiEngine.LegalMoves(snapshot, OurSide).Contains(move.Value))
            {
                MarkRecommendationFailure(snapshot, sideToMove);
                currentHint = null;
                hintOverlay.Clear();
                MoveText.Text = "推荐未通过己方合法性校验";
                SetStatus("引擎返回的走法未通过己方合法走法校验，已取消显示。", timer.IsEnabled);
                return;
            }

            recommendationFailureBoard = null;
            recommendationFailureSideToMove = 0;
            currentHint = move;
            var name = PieceLabel(position[move.Value.From]);
            var inferredNote = inferredSquares.Count > 0 ? "（橙圈待核对）" : string.Empty;
            MoveText.Text = $"{name}  {Coordinate(move.Value.From)} → {Coordinate(move.Value.To)}{inferredNote}";
            UpdateWinningChance(recommendation.SearchScore);
            var positionStatus = inferredSquares.Count > 0
                ? "当前局面含橙色标记的推断/变化位置；请核对标记。"
                : positionHistory is null
                    ? "未能恢复完整对局历史；走子后将自动识别并刷新推荐。"
                    : "已结合可信对局历史评估重复局面，优先保留取胜机会。走子后将自动识别并刷新。";
            SetStatus(positionStatus, timer.IsEnabled);
            if (screenGridArea is Rect gridArea)
                hintOverlay.ShowMove(gridArea, move.Value, false, ScreenTools.GetDpiScale(selectedWindow));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (revision == analysisRevision)
            {
                ReportAnalysisFailure(ex, snapshot, sideToMove);
            }
        }
        finally
        {
            finalRecommendationReceived = true;
            if (ReferenceEquals(recommendationCancellation, cancellation))
                recommendationCancellation = null;
            cancellation.Dispose();
            thinking = false;
            if (revision != analysisRevision && sideToMove == OurSide && !suppressHint &&
                !minimizedPaused && !manualPaused && lastBoard is not null)
                Recommend((char[])lastBoard.Clone());
        }
    }

    private async Task<RecommendationResult> CalculateRecommendationAsync(
        char[] position,
        string? enginePath,
        CancellationToken cancellationToken,
        IProgress<RecommendationResult> progress,
        PikafishPositionHistory? positionHistory,
        IReadOnlyList<XiangqiPositionHistoryEntry>? searchHistory,
        RecommendationSearchLimits searchLimits)
    {
        var side = OurSide;
        if (enginePath is not null)
        {
            var legalMoves = XiangqiEngine.LegalMoves(position, side);
            void ReportCandidate(PikafishAnalysisResult candidate)
            {
                if (candidate.BestMove is ChessMove move &&
                    legalMoves.Contains(move))
                    progress.Report(new RecommendationResult(move, candidate.Score));
            }

            var analysis = await pikafishSession.FindBestMoveAsync(
                enginePath, position, side, searchLimits.TimeLimitMilliseconds,
                cancellationToken, positionHistory, searchLimits.MaximumDepth,
                ReportCandidate);
            if (analysis.BestMove is not ChessMove externalMove ||
                !legalMoves.Contains(externalMove))
            {
                if (legalMoves.Count > 0 || analysis.BestMove is not null)
                    throw new PikafishEngineException("引擎未返回当前局面的己方合法着法。");
            }

            return new RecommendationResult(analysis.BestMove, analysis.Score);
        }

        var builtInLegalMoves = XiangqiEngine.LegalMoves(position, side);
        var builtIn = engine.AnalyzeBestMove(
            position, side, cancellationToken, searchLimits.TimeLimitMilliseconds,
            positionHistory: searchHistory,
            maximumDepth: searchLimits.MaximumDepth,
            progress: candidate =>
            {
                if (candidate.BestMove is ChessMove move &&
                    builtInLegalMoves.Contains(move))
                    progress.Report(new RecommendationResult(move, $"cp {candidate.Score}"));
            });
        return new RecommendationResult(builtIn.BestMove, $"cp {builtIn.Score}");
    }

    internal static string GetAnalysisFailureCategory(
        Exception exception,
        char[] position,
        int sideToMove)
    {
        var positionError = XiangqiEngine.GetPositionTurnValidationError(position, sideToMove);
        if (positionError is not null ||
            exception.Message.Contains("Unsupported position", StringComparison.OrdinalIgnoreCase) ||
            exception.Message.Contains("King can be captured", StringComparison.OrdinalIgnoreCase))
            return "position";
        return exception is PikafishEngineException ? "pikafish" : "assistant";
    }

    internal static string FormatAnalysisFailure(
        Exception exception,
        char[] position,
        int sideToMove)
    {
        var positionError = XiangqiEngine.GetPositionTurnValidationError(position, sideToMove);
        var category = GetAnalysisFailureCategory(exception, position, sideToMove);
        if (category == "position")
        {
            var detail = positionError ?? exception.Message;
            return $"棋盘/行棋方校验失败：{detail} 请核对助手棋盘和当前轮到方；识别有误时逐格校正并点击“完成校正”，若轮到对方请不要点击“到我走”，待对方落子后再继续。";
        }
        if (category == "pikafish")
            return $"Pikafish 引擎故障：{exception.Message} 已停止分析，未自动切换内置引擎。请检查应用目录中的 pikafish.exe、pikafish.nnue 及引擎路径后重试；也可在“对局设置”中手动选择内置引擎。";
        return $"助手分析流程异常：{exception.Message} 已停止分析，未自动切换内置引擎。请先重新识别棋盘；若问题持续，请提供 Data\\diagnostics\\board-scan.log。";
    }

    private void ReportPositionAnalysisFailure(char[] position, int failedSideToMove, string detail)
    {
        var exception = new InvalidOperationException(detail);
        ReportAnalysisFailure(exception, position, failedSideToMove);
    }

    private void ReportAnalysisFailure(Exception exception, char[] position, int failedSideToMove)
    {
        MarkRecommendationFailure(position, failedSideToMove);
        currentHint = null;
        hintOverlay.Clear();
        MoveText.Text = GetAnalysisFailureCategory(exception, position, failedSideToMove) switch
        {
            "position" => "棋盘/行棋方待核对 · 无推荐",
            "pikafish" => "Pikafish 故障 · 无推荐",
            _ => "助手分析异常 · 无推荐"
        };
        UpdateWinningChance(null);
        var category = GetAnalysisFailureCategory(exception, position, failedSideToMove);
        boardScanDiagnostics.Write(
            "analysis-failure",
            $"category={category} sideToMove={failedSideToMove} " +
            $"positionError={XiangqiEngine.GetPositionTurnValidationError(position, failedSideToMove) ?? "none"} " +
            $"exception={exception.GetType().Name}: {exception.Message}");
        SetStatus(FormatAnalysisFailure(exception, position, failedSideToMove), timer.IsEnabled);
    }

    internal static PikafishPositionHistory? CreatePikafishPositionHistory(
        char[] position,
        int sideToMove,
        IReadOnlyList<TrustedPositionNode> trustedPositions)
    {
        if (sideToMove is not (1 or -1) || trustedPositions.Count == 0)
            return null;

        var latest = trustedPositions[^1];
        if (latest.SideToMove != sideToMove ||
            !latest.Board.AsSpan().SequenceEqual(position))
            return null;

        var startIndex = trustedPositions.Count - 1;
        while (startIndex > 0)
        {
            var previous = trustedPositions[startIndex - 1];
            var current = trustedPositions[startIndex];
            if (previous.SideToMove is not (1 or -1) ||
                current.SideToMove != -previous.SideToMove ||
                current.LastMove is not ChessMove lastMove ||
                !XiangqiEngine.TryFindLegalMove(
                    previous.Board, current.Board, out var movingSide, out var actualMove) ||
                movingSide != previous.SideToMove ||
                actualMove != lastMove)
                break;

            startIndex--;
        }

        var initial = trustedPositions[startIndex];
        if (initial.SideToMove is not (1 or -1))
            return null;
        var moves = trustedPositions
            .Skip(startIndex + 1)
            .Select(node => node.LastMove)
            .ToArray();
        if (moves.Length == 0 || moves.Any(move => move is null))
            return null;

        return new PikafishPositionHistory(
            (char[])initial.Board.Clone(),
            initial.SideToMove,
            moves.Select(move => move!.Value).ToArray());
    }

    private static IReadOnlyList<XiangqiPositionHistoryEntry>? CreateXiangqiSearchHistory(
        PikafishPositionHistory? history)
    {
        if (history is null)
            return null;

        var entries = new List<XiangqiPositionHistoryEntry>(history.Moves.Count + 1)
        {
            new((char[])history.InitialBoard.Clone(), history.InitialSideToMove)
        };
        var board = (char[])history.InitialBoard.Clone();
        var sideToMove = history.InitialSideToMove;
        foreach (var move in history.Moves)
        {
            board[move.To] = board[move.From];
            board[move.From] = '\0';
            sideToMove = -sideToMove;
            entries.Add(new XiangqiPositionHistoryEntry((char[])board.Clone(), sideToMove));
        }

        return entries;
    }

    internal static HashSet<ChessMove> GetMovesCausingThirdOccurrence(
        char[] position,
        int sideToMove,
        IReadOnlyList<TrustedPositionNode> previousPositions)
    {
        if (!XiangqiEngine.IsValidPosition(position) || sideToMove is not (1 or -1))
            throw new ArgumentException("Repetition checks require a valid position and side to move.");

        var excludedMoves = new HashSet<ChessMove>();
        foreach (var move in XiangqiEngine.LegalMoves(position, sideToMove))
        {
            var next = (char[])position.Clone();
            next[move.To] = next[move.From];
            next[move.From] = '\0';
            var previousOccurrences = 0;
            foreach (var previous in previousPositions)
            {
                if (previous.SideToMove == -sideToMove &&
                    previous.Board.AsSpan().SequenceEqual(next))
                    previousOccurrences++;
            }

            if (previousOccurrences >= 2)
                excludedMoves.Add(move);
        }

        return excludedMoves;
    }

    internal static int? EstimateWinProbability(string? score)
    {
        if (string.IsNullOrWhiteSpace(score))
            return null;

        var parts = score.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !int.TryParse(
                parts[1], System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var value))
            return null;

        if (parts[0] == "mate")
            return value > 0 ? 99 : value < 0 ? 1 : 50;
        if (parts[0] != "cp")
            return null;

        var boundedScore = Math.Clamp(value, -4000, 4000);
        var probability = 100.0 / (1.0 + Math.Exp(-boundedScore / 400.0));
        return Math.Clamp((int)Math.Round(probability), 1, 99);
    }

    private void UpdateWinningChance(string? score)
    {
        var probability = EstimateWinProbability(score);
        WinningChanceText.Foreground = probability switch
        {
            >= 60 => Brushes.LightGreen,
            <= 40 => Brushes.Salmon,
            _ => Brushes.Gold
        };
        WinningChanceText.Text = probability is int value
            ? $"己方估算胜率：{value}%"
            : "己方估算胜率：暂无评分";
    }

    private void AnalyzeCurrentWinProbability(char[] position, int sideToMove)
    {
        if (sideToMove is not (1 or -1) || !XiangqiEngine.IsValidPosition(position) ||
            minimizedPaused || manualPaused || automaticRecoveryPending ||
            correctionBoard is not null || manualCorrectionActive)
            return;

        if (winProbabilityBoard is not null &&
            winProbabilitySideToMove == sideToMove &&
            winProbabilityBoard.AsSpan().SequenceEqual(position))
            return;

        winProbabilityCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        winProbabilityCancellation = cancellation;
        var snapshot = (char[])position.Clone();
        winProbabilityBoard = snapshot;
        winProbabilitySideToMove = sideToMove;
        var revision = analysisRevision;
        var enginePath = pikafishExecutablePath;
        UpdateWinningChance(ConvertScoreToOurSide(
            $"cp {XiangqiEngine.EvaluatePosition(snapshot, sideToMove)}", sideToMove));
        SetStatus("正在评估当前局面胜率…", timer.IsEnabled);
        _ = CompleteCurrentWinProbabilityAnalysisAsync(
            snapshot, sideToMove, enginePath, revision, cancellation);
    }

    private async Task CompleteCurrentWinProbabilityAnalysisAsync(
        char[] position,
        int sideToMove,
        string? enginePath,
        int revision,
        CancellationTokenSource cancellation)
    {
        try
        {
            var score = await CalculateCurrentPositionScoreAsync(
                position, sideToMove, enginePath, cancellation.Token);
            if (revision != analysisRevision || sideToMove != this.sideToMove ||
                lastBoard is null || !lastBoard.AsSpan().SequenceEqual(position) ||
                !ReferenceEquals(winProbabilityCancellation, cancellation))
                return;

            UpdateWinningChance(ConvertScoreToOurSide(score, sideToMove));
            SetStatus("当前局面胜率估算已完成。", timer.IsEnabled);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (revision == analysisRevision &&
                ReferenceEquals(winProbabilityCancellation, cancellation))
            {
                UpdateWinningChance(null);
                var category = GetAnalysisFailureCategory(ex, position, sideToMove);
                boardScanDiagnostics.Write(
                    "win-probability-failure",
                    $"category={category} sideToMove={sideToMove} " +
                    $"positionError={XiangqiEngine.GetPositionTurnValidationError(position, sideToMove) ?? "none"} " +
                    $"exception={ex.GetType().Name}: {ex.Message}");
                SetStatus(FormatAnalysisFailure(ex, position, sideToMove), timer.IsEnabled);
            }
        }
        finally
        {
            if (ReferenceEquals(winProbabilityCancellation, cancellation))
                winProbabilityCancellation = null;
            cancellation.Dispose();
        }
    }

    private async Task<string?> CalculateCurrentPositionScoreAsync(
        char[] position,
        int sideToMove,
        string? enginePath,
        CancellationToken cancellationToken)
    {
        if (enginePath is not null)
        {
            var analysis = await pikafishSession.FindBestMoveAsync(
                enginePath, position, sideToMove, WinProbabilitySearchMilliseconds,
                cancellationToken);
            return analysis.Score
                ?? throw new PikafishEngineException("Pikafish 未返回局面评分。");
        }

        var builtIn = await Task.Run(
            () => engine.AnalyzeBestMove(
                position, sideToMove, cancellationToken, WinProbabilitySearchMilliseconds),
            cancellationToken);
        return $"cp {builtIn.Score}";
    }

    internal static string? ConvertScoreToOurSide(string? score, int sideToMove)
    {
        if (sideToMove == OurSide)
            return score;
        if (sideToMove != -OurSide || string.IsNullOrWhiteSpace(score))
            return null;

        var parts = score.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || parts[0] is not ("cp" or "mate") ||
            !int.TryParse(
                parts[1], System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var value))
            return null;
        return $"{parts[0]} {-value}";
    }

    private void ShowProvisionalRecommendation(
        char[] position,
        RecommendationResult recommendation,
        int revision)
    {
        if (revision != analysisRevision || sideToMove != OurSide || suppressHint || !thinking ||
            correctionBoard is not null || automaticRecoveryPending || manualCorrectionActive ||
            pendingBoard is not null && lastBoard is not null &&
            !pendingBoard.SequenceEqual(lastBoard) ||
            lastBoard is null || !lastBoard.SequenceEqual(position) ||
            recommendation.Move is not ChessMove move)
            return;

        var name = PieceLabel(position[move.From]);
        var inferredNote = inferredSquares.Count > 0 ? "（橙圈待核对）" : string.Empty;
        var moveText =
            $"{name}  {Coordinate(move.From)} → {Coordinate(move.To)}{inferredNote}（分析中）";
        if (MoveText.Text != moveText)
            MoveText.Text = moveText;
        UpdateWinningChance(recommendation.SearchScore);
    }

    private void MarkRecommendationFailure(char[] position, int failedSideToMove)
    {
        recommendationFailureBoard = (char[])position.Clone();
        recommendationFailureSideToMove = failedSideToMove;
    }

    private bool ShowTerminalResultIfNeeded(char[] position)
    {
        var winner = XiangqiEngine.GetWinner(position, sideToMove);
        if (winner is null)
        {
            terminalBoard = null;
            terminalSideToMove = 0;
            return false;
        }

        if (terminalBoard is not null && terminalSideToMove == sideToMove &&
            terminalBoard.SequenceEqual(position))
        {
            if (!manualPaused && !minimizedPaused && !timer.IsEnabled &&
                !ScreenTools.IsMinimized(selectedWindow))
            {
                timer.Interval = TimeSpan.FromMilliseconds(TerminalPollingIntervalMilliseconds);
                timer.Start();
            }
            return true;
        }

        terminalBoard = (char[])position.Clone();
        terminalSideToMove = sideToMove;
        timer.Interval = TimeSpan.FromMilliseconds(TerminalPollingIntervalMilliseconds);
        if (!manualPaused && !minimizedPaused)
            timer.Start();
        else
            timer.Stop();
        InvalidateAnalysis();
        UpdateWinningChance(winner == OurSide ? "mate 1" : "mate -1");
        currentHint = null;
        suppressHint = true;
        hintOverlay.Clear();
        MoveText.Text = winner == 1 ? "己方获胜" : "己方判负";
        SetStatus(winner == 1
            ? "对方已无合法走法，按中国象棋规则判定己方获胜；当前局识别已停止，点击“新一局”开始下一局。"
            : "当前轮到己方但已无合法走法，按中国象棋规则判定己方负；当前局识别已停止，点击“新一局”开始下一局。",
            false);
        return true;
    }

    private void EnsureHintAnimation()
    {
        if (sideToMove != OurSide || suppressHint || currentHint is not ChessMove move ||
            screenGridArea is not Rect gridArea ||
            selectedWindow == IntPtr.Zero || hintOverlay.IsShowingMove)
            return;

        hintOverlay.ShowMove(gridArea, move, false, ScreenTools.GetDpiScale(selectedWindow));
    }

    private void RenderBoard(
        char[]? board = null,
        IReadOnlySet<int>? markedSquares = null,
        IReadOnlySet<int>? conflictSquares = null)
    {
        board ??= correctionBoard ?? lastBoard;
        markedSquares ??= inferredSquares;
        var canvasWidth = BoardCanvas.ActualWidth;
        var canvasHeight = BoardCanvas.ActualHeight;
        if (board is null || canvasWidth < 50 || canvasHeight < 50)
        {
            if (pendingSwapSquare is not null || pendingSwapBoard is not null)
            {
                pendingSwapSquare = null;
                pendingSwapBoard = null;
                CancelShortcutInteractionPause();
            }
            BoardCanvas.Children.Clear();
            renderedBoard = null;
            renderedMarkedSquares = Array.Empty<int>();
            renderedConflictSquares = Array.Empty<int>();
            renderedSwapSelectionSquare = null;
            return;
        }

        if (pendingSwapBoard is not null &&
            !pendingSwapBoard.AsSpan().SequenceEqual(board))
        {
            pendingSwapSquare = null;
            pendingSwapBoard = null;
            CancelShortcutInteractionPause();
        }

        var markedSnapshot = markedSquares.Count == 0
            ? Array.Empty<int>()
            : markedSquares.OrderBy(square => square).ToArray();
        var conflictSnapshot = conflictSquares is null || conflictSquares.Count == 0
            ? Array.Empty<int>()
            : conflictSquares.OrderBy(square => square).ToArray();
        if (renderedBoard is not null &&
            renderedCanvasWidth == canvasWidth &&
            renderedCanvasHeight == canvasHeight &&
            renderedGridArea == screenGridArea &&
            renderedBottomSideIsBlack == bottomIsBlack &&
            renderedBoard.AsSpan().SequenceEqual(board) &&
            renderedMarkedSquares.AsSpan().SequenceEqual(markedSnapshot) &&
            renderedConflictSquares.AsSpan().SequenceEqual(conflictSnapshot) &&
            renderedSwapSelectionSquare == pendingSwapSquare)
            return;

        XiangqiEngine.GetPositionValidationError(board, out var invalidRuleSquares);
        BoardCanvas.Children.Clear();

        var (originX, originY, pitchX, pitchY) = GetBoardGeometry();
        var gridWidth = pitchX * 8;
        var gridHeight = pitchY * 9;
        var gridBrush = new SolidColorBrush(Color.FromRgb(54, 100, 124));
        for (var row = 0; row < 10; row++)
            AddLine(originX, originY + row * pitchY, originX + gridWidth, originY + row * pitchY, gridBrush, 1);
        for (var col = 0; col < 9; col++)
        {
            var x = originX + col * pitchX;
            if (col is 0 or 8)
                AddLine(x, originY, x, originY + gridHeight, gridBrush, 1);
            else
            {
                AddLine(x, originY, x, originY + 4 * pitchY, gridBrush, 1);
                AddLine(x, originY + 5 * pitchY, x, originY + gridHeight, gridBrush, 1);
            }
        }

        DrawPalace(originX, originY, pitchX, pitchY, 0);
        DrawPalace(originX, originY, pitchX, pitchY, 7);
        DrawRiverText(originX, originY, pitchX, pitchY);

        for (var i = 0; i < 90; i++)
        {
            var piece = board[i];
            var row = i / 9;
            var col = i % 9;
            var x = originX + col * pitchX;
            var y = originY + row * pitchY;
            var diameter = Math.Min(42, Math.Min(pitchX, pitchY) * 0.76);
            if (piece == '\0')
            {
                if (conflictSquares?.Contains(i) == true)
                    AddConflictMarker(x, y, diameter);
                else if (markedSquares.Contains(i))
                    AddInferenceMarker(x, y, diameter, true);
                if (invalidRuleSquares.Contains(i))
                    AddRuleViolationMarker(x, y, diameter);
                continue;
            }
            var isRed = char.IsUpper(piece) != bottomIsBlack;
            var outer = new Ellipse
            {
                Width = diameter,
                Height = diameter,
                Fill = new SolidColorBrush(Color.FromRgb(17, 35, 51)),
                Stroke = new SolidColorBrush(isRed ? Color.FromRgb(255, 104, 119) : Color.FromRgb(127, 165, 190)),
                StrokeThickness = 1.5
            };
            Canvas.SetLeft(outer, x - diameter / 2);
            Canvas.SetTop(outer, y - diameter / 2);
            BoardCanvas.Children.Add(outer);
            var fontSize = Math.Min(24, Math.Min(pitchX, pitchY) * 0.48);
            var label = new TextBlock
            {
                Text = PieceLabel(piece),
                FontSize = fontSize,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(isRed ? Color.FromRgb(255, 115, 128) : Color.FromRgb(219, 234, 245)),
                Width = pitchX,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                IsHitTestVisible = false
            };
            label.Measure(new System.Windows.Size(pitchX, double.PositiveInfinity));
            Canvas.SetLeft(label, x - pitchX / 2);
            Canvas.SetTop(label, y - label.DesiredSize.Height / 2);
            BoardCanvas.Children.Add(label);
            if (conflictSquares?.Contains(i) == true)
                AddConflictMarker(x, y, diameter);
            else if (markedSquares.Contains(i))
                AddInferenceMarker(x, y, diameter, false);
            if (invalidRuleSquares.Contains(i))
                AddRuleViolationMarker(x, y, diameter);
        }

        if (pendingSwapSquare is int selectedSquare)
        {
            var row = selectedSquare / 9;
            var col = selectedSquare % 9;
            var x = originX + col * pitchX;
            var y = originY + row * pitchY;
            var diameter = Math.Min(42, Math.Min(pitchX, pitchY) * 0.76) + 10;
            var selection = new Ellipse
            {
                Width = diameter,
                Height = diameter,
                Fill = Brushes.Transparent,
                Stroke = new SolidColorBrush(Color.FromRgb(69, 220, 235)),
                StrokeThickness = 2.5,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(selection, x - diameter / 2);
            Canvas.SetTop(selection, y - diameter / 2);
            BoardCanvas.Children.Add(selection);
        }

        void AddLine(double x1, double y1, double x2, double y2, Brush brush, double thickness)
        {
            BoardCanvas.Children.Add(new Line
            {
                X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
                Stroke = brush, StrokeThickness = thickness
            });
        }

        void DrawPalace(double left, double top, double cellX, double cellY, int row)
        {
            AddLine(left + 3 * cellX, top + row * cellY, left + 5 * cellX, top + (row + 2) * cellY, gridBrush, 1);
            AddLine(left + 5 * cellX, top + row * cellY, left + 3 * cellX, top + (row + 2) * cellY, gridBrush, 1);
        }

        void DrawRiverText(double left, double top, double cellX, double cellY)
        {
            const double labelWidth = 2.25;
            var width = labelWidth * cellX;
            var fontSize = Math.Clamp(cellY * 0.36, 9, 14);
            DrawLabel("楚河", left + 0.875 * cellX);
            DrawLabel("漢界", left + 4.875 * cellX);

            void DrawLabel(string text, double labelLeft)
            {
                var label = new TextBlock
                {
                    Text = text,
                    Width = width,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.NoWrap,
                    Foreground = new SolidColorBrush(Color.FromRgb(68, 123, 146)),
                    FontSize = fontSize,
                    FontWeight = FontWeights.SemiBold,
                    IsHitTestVisible = false
                };
                label.Measure(new System.Windows.Size(width, double.PositiveInfinity));
                Canvas.SetLeft(label, labelLeft);
                Canvas.SetTop(label, top + 4.5 * cellY - label.DesiredSize.Height / 2);
                BoardCanvas.Children.Add(label);
            }
        }

        void AddInferenceMarker(double x, double y, double diameter, bool showQuestion)
        {
            var size = diameter + (showQuestion ? 2 : 8);
            var marker = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = Brushes.Transparent,
                Stroke = new SolidColorBrush(Color.FromRgb(255, 209, 102)),
                StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection { 2, 2 },
                IsHitTestVisible = false
            };
            Canvas.SetLeft(marker, x - size / 2);
            Canvas.SetTop(marker, y - size / 2);
            BoardCanvas.Children.Add(marker);
            if (!showQuestion) return;
            var question = new TextBlock
            {
                Text = "?",
                Foreground = new SolidColorBrush(Color.FromRgb(255, 209, 102)),
                FontWeight = FontWeights.Bold,
                FontSize = 17,
                Width = pitchX,
                Height = pitchY,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(question, x - pitchX / 2);
            Canvas.SetTop(question, y - pitchY / 2 - 1);
            BoardCanvas.Children.Add(question);
        }

        void AddConflictMarker(double x, double y, double diameter)
        {
            var size = diameter + 8;
            var marker = new System.Windows.Shapes.Rectangle
            {
                Width = size,
                Height = size,
                RadiusX = 4,
                RadiusY = 4,
                Fill = Brushes.Transparent,
                Stroke = new SolidColorBrush(Color.FromRgb(255, 158, 92)),
                StrokeThickness = 1.5,
                StrokeDashArray = new DoubleCollection { 2, 2 },
                IsHitTestVisible = false
            };
            Canvas.SetLeft(marker, x - size / 2);
            Canvas.SetTop(marker, y - size / 2);
            BoardCanvas.Children.Add(marker);
        }

        void AddRuleViolationMarker(double x, double y, double diameter)
        {
            var size = diameter + 12;
            var marker = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = Brushes.Transparent,
                Stroke = new SolidColorBrush(Color.FromRgb(255, 75, 75)),
                StrokeThickness = 2.5,
                StrokeDashArray = new DoubleCollection { 3, 1.5 },
                IsHitTestVisible = false
            };
            Canvas.SetLeft(marker, x - size / 2);
            Canvas.SetTop(marker, y - size / 2);
            BoardCanvas.Children.Add(marker);
        }

        renderedBoard = (char[])board.Clone();
        renderedMarkedSquares = markedSnapshot;
        renderedConflictSquares = conflictSnapshot;
        renderedSwapSelectionSquare = pendingSwapSquare;
        renderedGridArea = screenGridArea;
        renderedCanvasWidth = canvasWidth;
        renderedCanvasHeight = canvasHeight;
        renderedBottomSideIsBlack = bottomIsBlack;
    }

    private (double OriginX, double OriginY, double PitchX, double PitchY) GetBoardGeometry()
    {
        var sourceGrid = screenGridArea;
        var cellRatio = sourceGrid is Rect grid && grid.Width > 0 && grid.Height > 0
            ? grid.Width * 9 / (grid.Height * 8)
            : 1.0;
        var pitchY = Math.Min(
            (BoardCanvas.ActualWidth - 40) / (8.72 * cellRatio),
            (BoardCanvas.ActualHeight - 40) / 9.72);
        var pitchX = pitchY * cellRatio;
        var originX = (BoardCanvas.ActualWidth - pitchX * 8.72) / 2 + pitchX * 0.36;
        var originY = (BoardCanvas.ActualHeight - pitchY * 9.72) / 2 + pitchY * 0.36;
        return (originX, originY, pitchX, pitchY);
    }

    private void MainWindow_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!PieceReplacementPopup.IsOpen ||
            e.OriginalSource is not DependencyObject source ||
            PieceReplacementPopup.Child is not DependencyObject popupContent ||
            IsVisualOrLogicalDescendant(source, popupContent))
            return;

        PieceReplacementPopup.IsOpen = false;
        if (IsVisualOrLogicalDescendant(source, BoardCanvas))
            e.Handled = true;
    }

    private static bool IsVisualOrLogicalDescendant(
        DependencyObject element,
        DependencyObject ancestor)
    {
        for (DependencyObject? current = element; current is not null;)
        {
            if (ReferenceEquals(current, ancestor))
                return true;

            current = current switch
            {
                Visual or System.Windows.Media.Media3D.Visual3D =>
                    VisualTreeHelper.GetParent(current),
                ContentElement content =>
                    ContentOperations.GetParent(content) ??
                    (content as FrameworkContentElement)?.Parent,
                _ => LogicalTreeHelper.GetParent(current)
            };
        }

        return false;
    }

    private void BoardInputSurface_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ProcessBoardMouseDown(e.ChangedButton, e.GetPosition(BoardCanvas), Keyboard.Modifiers))
            e.Handled = true;
    }

    private bool ProcessBoardMouseDown(
        MouseButton button,
        Point point,
        ModifierKeys modifiers)
    {
        if (!BoardCanvas.IsHitTestVisible)
        {
            if (button is not (MouseButton.Left or MouseButton.Right))
                return false;

            var message = terminalBoard is not null
                ? "当前对局已结束，请点击“新一局”开始识别。"
                : manualPaused
                    ? "监控已手动暂停；点击“恢复监控”后才能继续识别棋盘。"
                    : minimizedPaused
                        ? "游戏窗口已最小化；还原窗口后会继续识别棋盘。"
                        : manualCorrectionActive
                            ? "手动校正尚未完成；请完成或取消校正后再操作棋盘。"
                            : selectedWindow == IntPtr.Zero
                                ? "尚未选择游戏窗口；请先选择窗口再识别棋盘。"
                                : !timer.IsEnabled
                                    ? "棋盘识别当前未运行；点击“恢复监控”后再试。"
                                    : "棋盘正在等待识别稳定，暂不能校正；请稍后再试。";
            SetStatus(message, timer.IsEnabled && !manualPaused && !minimizedPaused);
            return true;
        }

        return button switch
        {
            MouseButton.Left => HandleBoardLeftClick(point, modifiers),
            MouseButton.Right => HandleBoardRightClick(point, modifiers),
            _ => false
        };
    }

    private bool HandleBoardLeftClick(Point point, ModifierKeys modifiers)
    {
        var position = correctionBoard ?? lastBoard;
        if (position is null) return false;
        var square = HitTestSquare(point);
        if (square < 0) return false;
        if ((modifiers & ModifierKeys.Control) != 0)
        {
            HandleCtrlSwapClick(position, square);
            return true;
        }

        ClearPendingSwapSelection();
        ApplyManualCorrection(position, square, NextManualPiece(position[square]));
        return true;
    }

    private bool HandleBoardRightClick(Point point, ModifierKeys modifiers)
    {
        var position = correctionBoard ?? lastBoard;
        if (position is null) return false;
        var square = HitTestSquare(point);
        if (square < 0) return false;
        if ((modifiers & ModifierKeys.Control) != 0)
        {
            ClearPendingSwapSelection();
            BeginShortcutInteractionPause();
            ShowPieceReplacementPicker(position, square);
            return true;
        }

        ClearPendingSwapSelection();
        if (PieceReplacementPopup.IsOpen)
            PieceReplacementPopup.IsOpen = false;
        ApplyManualCorrection(position, square, '\0');
        return true;
    }

    private void InitializePieceReplacementPicker()
    {
        foreach (var piece in ManualPieceChoices)
        {
            PieceReplacementPicker.Items.Add(new ListBoxItem
            {
                Content = piece.Label,
                Foreground = char.IsUpper(piece.Code)
                    ? new SolidColorBrush(Color.FromRgb(242, 138, 131))
                    : new SolidColorBrush(Color.FromRgb(194, 208, 220)),
                Tag = piece.Code.ToString()
            });
        }
    }

    private bool ApplyShortcutSwap(int firstSquare, int secondSquare)
    {
        var position = correctionBoard ?? lastBoard;
        if (position is null ||
            firstSquare is < 0 or >= 90 ||
            secondSquare is < 0 or >= 90 ||
            firstSquare == secondSquare)
        {
            SetStatus("无法交换：请在当前棋盘上选择两个不同的格点。", timer.IsEnabled);
            return false;
        }

        var firstPiece = position[firstSquare];
        var secondPiece = position[secondSquare];
        if (firstPiece == secondPiece)
        {
            SetStatus(
                firstPiece == '\0' ? "两个格点均为空，无需交换。" : "两枚棋子的识别相同，无需交换。",
                timer.IsEnabled);
            return false;
        }

        ApplyManualCorrection(position, firstSquare, secondPiece);
        if (correctionBoard is not { } afterFirstCorrection)
            throw new InvalidOperationException("The first square correction did not produce a board.");
        ApplyManualCorrection(afterFirstCorrection, secondSquare, firstPiece);
        SetShortcutCorrectionPendingStatus();
        return true;
    }

    private bool ApplyShortcutReplacement(int square, char piece)
    {
        var position = correctionBoard ?? lastBoard;
        if (position is null ||
            square is < 0 or >= 90 ||
            ManualPieceCycle.IndexOf(piece) <= 0)
        {
            SetStatus("无法替换：请在当前棋盘格选择一个红黑棋子。", timer.IsEnabled);
            return false;
        }

        if (position[square] == piece)
        {
            SetStatus("该格已经是所选棋子，无需替换。", timer.IsEnabled);
            return false;
        }

        ApplyManualCorrection(position, square, piece);
        SetShortcutCorrectionPendingStatus();
        return true;
    }

    private void SetShortcutCorrectionPendingStatus()
    {
        var unresolvedSquares = CountMarkedCorrectionSquares();
        var unresolvedStatus = unresolvedSquares > 0
            ? $"仍有 {unresolvedSquares} 格待核对；"
            : string.Empty;
        var position = correctionBoard ?? lastBoard;
        var validationError = position is null
            ? null
            : XiangqiEngine.GetPositionValidationError(position);
        var validationStatus = validationError is null
            ? "当前局面通过规则校验；"
            : $"规则检查未通过：{validationError} ";
        SetStatus(
            $"快捷校正已应用并保留在手动校正中；{validationStatus}{unresolvedStatus}" +
            "请检查棋盘，确认无误后点击“完成校正”提交。",
            timer.IsEnabled);
    }

    private void HandleCtrlSwapClick(char[] position, int square)
    {
        if (pendingSwapSquare is not int firstSquare || pendingSwapBoard is null)
        {
            BeginShortcutInteractionPause();
            pendingSwapSquare = square;
            pendingSwapBoard = (char[])position.Clone();
            RenderBoard(position, inferredSquares, correctionConflictSquares);
            SetStatus(
                $"已选中第 {square / 9 + 1} 行第 {square % 9 + 1} 列格点" +
                $"{(position[square] == '\0' ? "（空格）" : "（棋子）")}；" +
                "继续按住 Ctrl 左键点击另一格交换。再次点击本格可取消。",
                timer.IsEnabled);
            return;
        }

        if (!position.AsSpan().SequenceEqual(pendingSwapBoard))
        {
            ClearPendingSwapSelection();
            SetStatus("棋盘在选择期间发生变化，已取消交换；请重新选择两枚棋子。", timer.IsEnabled);
            return;
        }

        var firstPiece = position[firstSquare];
        var secondPiece = position[square];
        ClearPendingSwapSelection(resumeShortcutInteraction: false);
        if (firstSquare == square)
        {
            CancelShortcutInteractionPause();
            SetStatus("已取消棋子交换。", timer.IsEnabled);
            return;
        }
        if (!ApplyShortcutSwap(firstSquare, square))
            CancelShortcutInteractionPause();
    }

    private void ClearPendingSwapSelection(bool resumeShortcutInteraction = true)
    {
        if (pendingSwapSquare is null && pendingSwapBoard is null)
            return;

        pendingSwapSquare = null;
        pendingSwapBoard = null;
        if (resumeShortcutInteraction)
            CancelShortcutInteractionPause();
        RenderBoard();
    }

    private void ShowPieceReplacementPicker(char[] position, int square)
    {
        PieceReplacementPicker.SelectedIndex = -1;
        pieceReplacementSquare = square;
        pieceReplacementBoard = (char[])position.Clone();

        var (originX, originY, pitchX, pitchY) = GetBoardGeometry();
        var pieceX = originX + square % 9 * pitchX;
        var pieceY = originY + square / 9 * pitchY;
        const double popupWidth = 136;
        const double popupHeight = 308;
        var horizontalOffset = pieceX + pitchX * 0.55;
        if (horizontalOffset + popupWidth > BoardCanvas.ActualWidth)
            horizontalOffset = pieceX - pitchX * 0.55 - popupWidth;
        horizontalOffset = Math.Clamp(horizontalOffset, 0, Math.Max(0, BoardCanvas.ActualWidth - popupWidth));
        var verticalOffset = Math.Clamp(
            pieceY - 16,
            0,
            Math.Max(0, BoardCanvas.ActualHeight - popupHeight));

        PieceReplacementPopup.HorizontalOffset = horizontalOffset;
        PieceReplacementPopup.VerticalOffset = verticalOffset;
        PieceReplacementPopup.IsOpen = true;
        SetStatus("请选择要替换成的红黑棋子；点击棋盘外可取消。", timer.IsEnabled);
    }

    private void PieceReplacementPicker_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (pieceReplacementSquare is not int square ||
            pieceReplacementBoard is null ||
            PieceReplacementPicker.SelectedItem is not ListBoxItem selectedItem ||
            selectedItem.Tag is not string pieceCode ||
            pieceCode.Length != 1)
            return;

        var position = correctionBoard ?? lastBoard;
        var originalBoard = pieceReplacementBoard;
        pieceReplacementSquare = null;
        pieceReplacementBoard = null;
        PieceReplacementPopup.IsOpen = false;
        if (position is null || !position.AsSpan().SequenceEqual(originalBoard))
        {
            CancelShortcutInteractionPause();
            SetStatus("棋盘在选择棋子期间发生变化；替换已取消，请重新识别后再试。", timer.IsEnabled);
            return;
        }

        var piece = pieceCode[0];
        if (bottomIsBlack)
            piece = MapDisplayedPieceToBoard(piece);
        if (!ApplyShortcutReplacement(square, piece))
            CancelShortcutInteractionPause();
    }

    private void PieceReplacementPopup_Closed(object? sender, EventArgs e)
    {
        var wasSelectionPending = pieceReplacementSquare.HasValue;
        pieceReplacementSquare = null;
        pieceReplacementBoard = null;
        PieceReplacementPicker.SelectedIndex = -1;
        if (wasSelectionPending)
        {
            CancelShortcutInteractionPause();
            SetStatus("已取消棋子替换。", timer.IsEnabled);
        }
    }

    private void PieceReplacementPicker_PreviewKeyDown(
        object sender,
        System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;

        PieceReplacementPopup.IsOpen = false;
        e.Handled = true;
    }

    private void UndoCorrection_Click(object sender, RoutedEventArgs e)
    {
        if (manualCorrectionUndoHistory.Count == 0 ||
            (correctionBoard ?? lastBoard) is not { } currentBoard)
        {
            UpdateCorrectionUndoButton();
            return;
        }

        var stateIndex = manualCorrectionUndoHistory.Count - 1;
        var state = manualCorrectionUndoHistory[stateIndex];
        manualCorrectionUndoHistory.RemoveAt(stateIndex);

        var restored = (char[])currentBoard.Clone();
        restored[state.Square] = state.PreviousPiece;
        correctionBoard = restored;
        manualEdits[state.Square] = state.WasManuallyEdited;
        manualPieces[state.Square] = state.PreviousManualPiece;
        RestoreSetValue(inferredSquares, state.Square, state.WasInferred);
        RestoreSetValue(correctionConflictSquares, state.Square, state.WasConflict);
        manuallyConfirmedBoard = state.PreviousManuallyConfirmedBoard is null
            ? null
            : (char[])state.PreviousManuallyConfirmedBoard.Clone();
        manuallyConfirmedSideToMove = state.PreviousManuallyConfirmedSideToMove;
        trustedPositionNodes.Clear();
        trustedPositionNodes.AddRange(state.PreviousTrustedNodes);
        calibrationComparisonPending = state.PreviousCalibrationComparisonPending;
        manuallyConfirmedPositionIsRuleInvalid =
            state.PreviousManuallyConfirmedPositionIsRuleInvalid;
        manualCorrectionCount = manualEdits.Count(value => value);
        pendingBoard = null;
        pendingCount = 0;
        currentHint = null;
        suppressHint = true;
        hintOverlay.Clear();
        BoardCanvas.IsHitTestVisible = true;
        RenderBoard(restored, inferredSquares, correctionConflictSquares);
        UpdateCorrectionUndoButton();

        var unresolvedSquares = CountMarkedCorrectionSquares();
        var validationError = XiangqiEngine.GetPositionValidationError(restored);
        CalibrationStatusText.Text = $"修正中 · {manualCorrectionCount} 格";
        MoveText.Text = unresolvedSquares > 0
            ? $"还需核对 {unresolvedSquares} 格"
            : validationError is null ? "校正待提交" : "局面待校正";
        SetStatus(unresolvedSquares > 0
            ? $"已撤销上一步；当前还有 {unresolvedSquares} 格待核对，可继续修正或再次撤销。"
            : validationError is null
                ? "已撤销上一步；棋盘规则校验通过，但修改尚未提交。点击“完成校正”保存，或继续修改。"
                : $"已撤销上一步；棋盘仍未通过规则校验：{validationError}",
            timer.IsEnabled);
    }

    private static char NextManualPiece(char current)
    {
        var at = ManualPieceCycle.IndexOf(current);
        return ManualPieceCycle[(at + 1 + ManualPieceCycle.Length) % ManualPieceCycle.Length];
    }

    private static char MapDisplayedPieceToBoard(char piece) =>
        char.IsUpper(piece) ? char.ToLowerInvariant(piece) : char.ToUpperInvariant(piece);

    private void ApplyManualCorrection(char[] position, int square, char piece)
    {
        manualCorrectionUndoHistory.Add(new ManualCorrectionUndoState(
            square,
            position[square],
            manualEdits[square],
            manualPieces[square],
            inferredSquares.Contains(square),
            correctionConflictSquares.Contains(square),
            manuallyConfirmedBoard is null ? null : (char[])manuallyConfirmedBoard.Clone(),
            manuallyConfirmedSideToMove,
            trustedPositionNodes.ToArray(),
            calibrationComparisonPending,
            manuallyConfirmedPositionIsRuleInvalid));
        UpdateCorrectionUndoButton();

        if (manuallyConfirmedPositionIsRuleInvalid)
        {
            manuallyConfirmedBoard = null;
            manuallyConfirmedSideToMove = 0;
            trustedPositionNodes.Clear();
            calibrationComparisonPending = false;
        }
        manuallyConfirmedPositionIsRuleInvalid = false;
        var corrected = (char[])position.Clone();
        corrected[square] = piece;
        BeginManualCorrection();
        InvalidateAnalysis();
        correctionBoard = corrected;
        inferredSquares.Remove(square);
        correctionConflictSquares.Remove(square);
        if (!manualEdits.Any(value => value))
            manualCorrectionCount = 0;
        manualEdits[square] = true;
        manualPieces[square] = piece;
        manualCorrectionCount = manualEdits.Count(value => value);
        pendingBoard = null;
        pendingCount = 0;
        currentHint = null;
        hintOverlay.Clear();
        suppressHint = true;

        var remainingSquares = new HashSet<int>(inferredSquares);
        remainingSquares.UnionWith(correctionConflictSquares);
        if (remainingSquares.Count > 0 || !XiangqiEngine.IsValidPosition(corrected))
        {
            BoardCanvas.IsHitTestVisible = true;
            RenderBoard(corrected, inferredSquares, correctionConflictSquares);
            var remainingUncertain = remainingSquares.Count;
            var correctedSquareCount = manualCorrectionCount;
            var validationError = XiangqiEngine.GetPositionValidationError(corrected);
            var validationNote = validationError is null ? string.Empty : $"当前规则问题：{validationError} ";
            MoveText.Text = remainingUncertain > 0
                ? $"还需核对 {remainingUncertain} 格"
                : "局面待校正";
            CalibrationStatusText.Text = $"修正中 · {correctedSquareCount} 格";
            SetStatus(remainingUncertain > 0
                ? $"已修正 {correctedSquareCount} 格；还有 {remainingUncertain} 处待核对。{validationNote}自动扫描已暂停，完成后会保存并恢复。"
                : $"已修正 {correctedSquareCount} 格，但局面仍未通过规则校验：{validationError}请继续校正，或右键清空错误棋子。",
                timer.IsEnabled);
            return;
        }

        BoardCanvas.IsHitTestVisible = true;
        RenderBoard(corrected, inferredSquares, correctionConflictSquares);
        CalibrationStatusText.Text = $"待提交 · {manualCorrectionCount} 格";
        MoveText.Text = "校正待提交";
        SetStatus(
            $"棋盘规则校验通过；{manualCorrectionCount} 格修改尚未提交。点击“完成校正”保存并继续，或使用“撤销上一步”继续修正。",
            timer.IsEnabled);
    }

    private string SaveRecognitionSamples(char[] corrected)
    {
        var savedPaths = new List<string>();
        var warnings = new List<string>();
        for (var square = 0; square < manualEdits.Length; square++)
        {
            if (!manualEdits[square]) continue;
            var (path, warning) = SaveRecognitionSample(square, corrected[square]);
            if (path is not null) savedPaths.Add(path);
            if (warning is not null) warnings.Add(warning);
        }

        var status = savedPaths.Count == 0
            ? string.Empty
            : $"已保存 {savedPaths.Count} 张误识别格样本到 {System.IO.Path.GetDirectoryName(savedPaths[0])}。";
        if (savedPaths.Count > 0)
            warnings.Add(ReloadRecognitionSamples());
        return string.Join(" ", new[] { status }.Concat(warnings).Where(message => message.Length > 0));
    }

    private string ReloadRecognitionSamples()
    {
        try
        {
            var samples = recognitionSampleStore.LoadSamples(
                out var skippedSamples, out var cleanupWarning);
            vision = new BoardVision(samples);
            var loadedMessage = skippedSamples == 0
                ? "本次校正样本已立即用于后续识别。"
                : $"本次校正样本已加载；另有 {skippedSamples} 个损坏样本被忽略。";
            return cleanupWarning is null
                ? loadedMessage
                : $"{loadedMessage} 清理旧样本失败：{cleanupWarning}";
        }
        catch (Exception ex) when (IsRecognitionSampleException(ex))
        {
            return $"样本已保存，但刷新识别模板失败：{ex.Message}";
        }
    }

    private (string? Path, string? Warning) SaveRecognitionSample(int square, char correctedPiece)
    {
        if (latestObservedImage is null || latestObservedBoard is null ||
            latestObservedBoard[square] == correctedPiece)
            return (null, null);

        var grid = latestObservedGrid ?? GetApproximateGrid(latestObservedImage);
        try
        {
            var result = recognitionSampleStore.SaveSquare(
                latestObservedImage, grid, square, latestObservedBoard[square],
                correctedPiece, bottomIsBlack);
            var warning = result.CleanupWarning is null
                ? null
                : $"样本已保存，但清理旧样本失败：{result.CleanupWarning}";
            return (result.Path, warning);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Security.SecurityException or ArgumentException or
                                   InvalidOperationException)
        {
            return (null, $"无法保存误识别格样本：{ex.Message}");
        }
    }

    private static Rect GetApproximateGrid(BitmapSource image)
    {
        const double margin = 0.36;
        var pitchX = (image.PixelWidth - 1.0) / (8 + 2 * margin);
        var pitchY = (image.PixelHeight - 1.0) / (9 + 2 * margin);
        return new Rect(margin * pitchX, margin * pitchY, 8 * pitchX, 9 * pitchY);
    }

    private int HitTestSquare(Point point)
    {
        var (originX, originY, pitchX, pitchY) = GetBoardGeometry();
        if (pitchX <= 0 || pitchY <= 0) return -1;
        var col = (int)Math.Round((point.X - originX) / pitchX);
        var row = (int)Math.Round((point.Y - originY) / pitchY);
        if (row is < 0 or > 9 || col is < 0 or > 8) return -1;
        return Math.Abs(point.X - (originX + col * pitchX)) <= pitchX * 0.42 &&
               Math.Abs(point.Y - (originY + row * pitchY)) <= pitchY * 0.42
            ? row * 9 + col
            : -1;
    }

    private void InvalidateAnalysis()
    {
        analysisRevision++;
        recommendationCancellation?.Cancel();
        winProbabilityCancellation?.Cancel();
        winProbabilityCancellation = null;
        winProbabilityBoard = null;
        winProbabilitySideToMove = 0;
        UpdateWinningChance(null);
        if (StatusText.Text.StartsWith("当前显示合法候选；", StringComparison.Ordinal) ||
            StatusText.Text.StartsWith("正在评估当前局面胜率", StringComparison.Ordinal))
            SetStatus("棋盘状态已变化，旧局面分析已停止。", timer.IsEnabled);
    }

    private void PauseAnalysisForUnreliableObservation()
    {
        InvalidateAnalysis();
        currentHint = null;
        suppressHint = true;
        sideToMove = 0;
        hintOverlay.Clear();
    }

    private void BeginAutomaticRecovery()
    {
        if (!automaticRecoveryPending)
            automaticRecoveryUnresolvedFrames = 0;
        automaticRecoveryPending = true;
    }

    private void ClearManualConfirmation()
    {
        ClearManualCorrectionUndoHistory();
        manuallyConfirmedBoard = null;
        manuallyConfirmedSideToMove = 0;
        terminalBoard = null;
        terminalSideToMove = 0;
        trustedPositionNodes.Clear();
        positionVersion = 0;
        calibrationComparisonPending = false;
        manuallyConfirmedPositionIsRuleInvalid = false;
        manualCorrectionCount = 0;
        manualCorrectionActive = false;
        resumeMonitoringAfterManualCorrection = false;
        correctionConflictSquares.Clear();
        CalibrationStatusText.Text = "未校正";
    }

    private void BeginManualCorrection()
    {
        if (manualCorrectionActive)
            return;

        manualCorrectionActive = true;
        resumeMonitoringAfterManualCorrection = timer.IsEnabled && !manualPaused;
        timer.Stop();
    }

    private void BeginShortcutInteractionPause()
    {
        if (manualCorrectionActive || !timer.IsEnabled || manualPaused ||
            minimizedPaused || selectedWindow == IntPtr.Zero)
            return;

        shortcutInteractionOwnsManualCorrection = true;
        BeginManualCorrection();
    }

    private void CancelShortcutInteractionPause()
    {
        if (!shortcutInteractionOwnsManualCorrection)
            return;

        shortcutInteractionOwnsManualCorrection = false;
        var shouldResumeMonitoring = resumeMonitoringAfterManualCorrection && !manualPaused;
        manualCorrectionActive = false;
        resumeMonitoringAfterManualCorrection = false;
        if (!shouldResumeMonitoring || selectedWindow == IntPtr.Zero)
            return;
        if (ScreenTools.IsMinimized(selectedWindow))
        {
            minimizedPaused = true;
            allowResync = true;
            return;
        }

        timer.Start();
    }

    private void FinishManualCorrection()
    {
        ClearManualCorrectionUndoHistory();
        var shouldResumeMonitoring =
            selectedWindow != IntPtr.Zero && !manualPaused && terminalBoard is null;
        manualCorrectionActive = false;
        resumeMonitoringAfterManualCorrection = false;
        shortcutInteractionOwnsManualCorrection = false;
        correctionConflictSquares.Clear();
        if (!shouldResumeMonitoring || selectedWindow == IntPtr.Zero)
            return;
        if (ScreenTools.IsMinimized(selectedWindow))
        {
            minimizedPaused = true;
            allowResync = true;
            return;
        }
        minimizedPaused = false;
        timer.Start();
    }

    private void ClearManualCorrectionUndoHistory()
    {
        manualCorrectionUndoHistory.Clear();
        UpdateCorrectionUndoButton();
    }

    private void UpdateCorrectionUndoButton()
    {
        if (UndoCorrectionButton is null)
            return;

        UndoCorrectionButton.IsEnabled = manualCorrectionUndoHistory.Count > 0;
        UndoCorrectionButton.ToolTip = manualCorrectionUndoHistory.Count == 0
            ? "没有可撤销的未提交手动校正"
            : $"撤销最近一步未提交的手动校正（剩余 {manualCorrectionUndoHistory.Count} 步）";
    }

    private int CountMarkedCorrectionSquares()
    {
        var count = 0;
        for (var square = 0; square < 90; square++)
            if (inferredSquares.Contains(square) || correctionConflictSquares.Contains(square))
                count++;
        return count;
    }

    private void UpdateRecognitionSummary()
    {
        var pendingSquares = CountMarkedCorrectionSquares();
        RecognitionSummaryText.Text = latestObservationAt == DateTime.MinValue
            ? $"识别模式：无有效识别 · 待确认 {pendingSquares} 格 · 推断 {inferredSquares.Count} 格"
            : $"识别模式：{latestRecognitionMode} · 待确认 {pendingSquares} 格 · 推断 {inferredSquares.Count} 格 · " +
              $"{latestObservationAt.ToLocalTime():HH:mm:ss}";
    }

    private static void RestoreSetValue(HashSet<int> values, int square, bool contains)
    {
        if (contains)
            values.Add(square);
        else
            values.Remove(square);
    }

    private void ClearLatestObservation()
    {
        latestObservedBoard = null;
        latestObservedImage = null;
        latestObservedGrid = null;
        latestObservedOccupancy = null;
        latestObservedPieceScores = new Dictionary<int, Dictionary<char, double>>();
        latestObservedUncertainSquares = Array.Empty<int>();
        latestObservationAt = DateTime.MinValue;
        latestRecognitionMode = "无有效识别";
    }

    private void ResetObservationContinuity()
    {
        pendingBoard = null;
        pendingCount = 0;
        ResetOpeningCandidateState();
        automaticRecoveryUnresolvedFrames = 0;
        captureVisualConfirmationFrames = 0;
        expeditePolling = true;
        ClearLatestObservation();
        UpdateRecognitionSummary();
        SetPollingIntervalForSide();
    }

    private void ResetOpeningCandidateState()
    {
        newGameOpeningCandidateFrames = 0;
        pendingNewGameOpeningMissingSquare = null;
        rejectedOpeningCandidateSignature = null;
        verifiedOpeningCandidateSignature = null;
        verifiedOpeningCandidateBoard = null;
        verifiedOpeningCandidateSideToMove = 0;
        inferredNewGameOpeningSquare = null;
    }

    private string? RecordTrustedPositionNode(
        char[] position,
        int sideToMove,
        bool refreshSavedRecord = false)
    {
        if (position.Length != 90 || sideToMove is not (-1 or 0 or 1))
            throw new ArgumentException("A trusted position requires 90 squares and a valid side to move.");

        var snapshot = (char[])position.Clone();
        if (sideToMove == 0)
            sideToMove = InferSideToMoveFromTrustedHistory(snapshot);
        this.sideToMove = sideToMove;
        SetPollingIntervalForSide();
        var latest = LatestTrustedPositionNode;
        var isNewNode = latest is null ||
                        latest.SideToMove != sideToMove ||
                        !latest.Board.SequenceEqual(snapshot);
        if (isNewNode)
        {
            ChessMove? lastMove = null;
            if (latest is not null &&
                XiangqiEngine.TryFindLegalMove(latest.Board, snapshot, out _, out var move))
                lastMove = move;

            var version = ++positionVersion;
            trustedPositionNodes.Add(new TrustedPositionNode(snapshot, sideToMove, version, lastMove));
            if (trustedPositionNodes.Count > MaximumTrustedPositionNodes)
                trustedPositionNodes.RemoveAt(0);
        }

        manuallyConfirmedBoard = (char[])snapshot.Clone();
        manuallyConfirmedSideToMove = sideToMove;
        manuallyConfirmedPositionIsRuleInvalid = !XiangqiEngine.IsValidPosition(snapshot);
        var saveWarning = isNewNode || refreshSavedRecord
            ? SavePositionRecord(snapshot, sideToMove)
            : null;
        if (sideToMove == -1 && !manuallyConfirmedPositionIsRuleInvalid &&
            correctionBoard is null && inferredSquares.Count == 0 &&
            !automaticRecoveryPending && !manualCorrectionActive &&
            !manualPaused && !minimizedPaused && terminalBoard is null)
            AnalyzeCurrentWinProbability(snapshot, sideToMove);
        return saveWarning;
    }

    private int InferSideToMoveFromTrustedHistory(char[] position)
    {
        if (!XiangqiEngine.IsValidPosition(position) || trustedPositionNodes.Count == 0)
            return 0;

        var occupiedSquares = position.Select(piece => piece != '\0').ToArray();
        var firstCandidateIndex = Math.Max(
            0, trustedPositionNodes.Count - 1 - MaximumHistoryRecoveryCandidates);
        var inferredSideToMove = 0;
        for (var index = trustedPositionNodes.Count - 1; index >= firstCandidateIndex; index--)
        {
            var node = trustedPositionNodes[index];
            if (node.SideToMove is not (1 or -1))
                continue;

            int candidateSideToMove;
            if (node.Board.SequenceEqual(position))
                candidateSideToMove = node.SideToMove;
            else if (XiangqiEngine.TryTrackPositionFromObservation(
                         node.Board, position, occupiedSquares,
                         out var trackedPosition, out var movingSide, out _,
                         null, node.SideToMove, true) &&
                     movingSide is 1 or -1 &&
                     trackedPosition.SequenceEqual(position))
                candidateSideToMove = -movingSide;
            else
                continue;

            if (inferredSideToMove != 0 && inferredSideToMove != candidateSideToMove)
                return 0;
            inferredSideToMove = candidateSideToMove;
        }

        return inferredSideToMove;
    }

    private string? SavePositionRecord(char[] position, int movingSide)
    {
        try
        {
            var history = trustedPositionNodes
                .Select(node => new SavedPositionNode(
                    new string(node.Board.Select(piece => piece == '\0' ? '.' : piece).ToArray()),
                    node.SideToMove,
                    node.Version,
                    node.LastMove))
                .ToArray();
            savedPosition = positionRecordStore.Save(
                position, movingSide, bottomIsBlack, history);
            positionRecordError = null;
            return null;
        }
        catch (Exception ex) when (IsPositionRecordException(ex))
        {
            positionRecordError = ex.Message;
            return $"棋盘已在当前运行中确认，但无法保存供下次使用的记录：{ex.Message}";
        }
    }

    private void RestoreSavedTrustedHistory()
    {
        if (trustedPositionNodes.Count != 0 || savedPosition?.History is not { } history)
            return;

        foreach (var node in history)
            trustedPositionNodes.Add(new TrustedPositionNode(
                PositionRecordStore.DecodeBoard(node.Board),
                node.SideToMove,
                node.Version,
                node.LastMove));
        positionVersion = trustedPositionNodes[^1].Version;
    }

    private void RestoreSavedCalibrationForComparison()
    {
        if (savedPosition is null || manuallyConfirmedBoard is not null ||
            LatestTrustedPositionNode is not null)
            return;

        RestoreSavedTrustedHistory();
        if (LatestTrustedPositionNode is null)
        {
            trustedPositionNodes.Add(new TrustedPositionNode(
                PositionRecordStore.DecodeBoard(savedPosition.Board),
                savedPosition.SideToMove,
                1,
                null));
            positionVersion = 1;
        }

        var latest = LatestTrustedPositionNode!;
        manuallyConfirmedBoard = (char[])latest.Board.Clone();
        manuallyConfirmedSideToMove = latest.SideToMove;
        sideToMove = latest.SideToMove;
        bottomIsBlack = savedPosition.BottomSideIsBlack;
        manuallyConfirmedPositionIsRuleInvalid = !XiangqiEngine.IsValidPosition(latest.Board);
        calibrationComparisonPending = !manuallyConfirmedPositionIsRuleInvalid;
        CalibrationStatusText.Text = "已载入上次校正";
    }

    private static bool IsPositionRecordException(Exception exception) =>
        exception is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or
            System.Security.SecurityException;

    private static bool IsRecognitionSampleException(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    private static bool IsEngineSettingsException(Exception exception) =>
        exception is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or
            System.Security.SecurityException or ArgumentException or NotSupportedException;

    private static string WithSaveWarning(string message, string? warning) =>
        warning is null ? message : $"{message} {warning}";

    private void SetPollingIntervalForSide()
    {
        var interval = automaticRecoveryPending || expeditePolling ||
                       pendingCount is > 0 and < RequiredStableFrames
            ? PendingPollingIntervalMilliseconds
            : sideToMove == -1
                ? OpponentPollingIntervalMilliseconds
                : BasePollingIntervalMilliseconds;
        timer.Interval = TimeSpan.FromMilliseconds(interval);
    }

    private void ResetGameTrackingState(bool clearBoardRegion)
    {
        InvalidateAnalysis();
        timer.Stop();
        windowStateTimer.Stop();
        regionSelector?.Close();
        regionSelector = null;
        if (clearBoardRegion)
        {
            boardArea = null;
            relativeArea = Rect.Empty;
            bottomIsBlack = false;
        }
        screenGridArea = null;
        lastBoard = null;
        recommendationFailureBoard = null;
        recommendationFailureSideToMove = 0;
        correctionBoard = null;
        pendingBoard = null;
        pendingCount = 0;
        ResetOpeningCandidateState();
        newGameAwaitingPosition = false;
        timer.Interval = TimeSpan.FromMilliseconds(BasePollingIntervalMilliseconds);
        ClearManualConfirmation();
        ClearLatestObservation();
        Array.Clear(manualEdits);
        Array.Clear(manualPieces);
        inferredSquares.Clear();
        correctionConflictSquares.Clear();
        calibrationComparisonPending = false;
        automaticRecoveryPending = false;
        automaticRecoveryUnresolvedFrames = 0;
        captureVisualConfirmationFrames = 0;
        terminalBoard = null;
        terminalSideToMove = 0;
        positionRecoveryDiagnostic = null;
        expeditePolling = false;
        manuallyConfirmedPositionIsRuleInvalid = false;
        inferredNewGameOpeningSquare = null;
        targetWindowWasForeground = false;
        manualCorrectionCount = 0;
        manualCorrectionActive = false;
        resumeMonitoringAfterManualCorrection = false;
        manualPaused = false;
        minimizedPaused = false;
        allowResync = false;
        sideToMove = bottomIsBlack ? -1 : 1;
        lastAutoScan = DateTime.MinValue;
        lastVisibleCapture = DateTime.MinValue;
        currentHint = null;
        suppressHint = true;
        BoardCanvas.IsHitTestVisible = true;
        hintOverlay.Clear();
        UpdateWinningChance(null);
        CalibrationStatusText.Text = "未校正";
        PieceCountText.Text = "等待棋盘识别";
        MoveText.Text = "等待棋盘识别";
        if (selectedWindow != IntPtr.Zero)
            windowStateTimer.Start();
    }

    private void ResetBoard_Click(object sender, RoutedEventArgs e)
    {
        ResetGameTrackingState(clearBoardRegion: false);
        lastBoard = XiangqiEngine.StartingPosition();
        var saveWarning = RecordTrustedPositionNode(
            lastBoard, sideToMove, refreshSavedRecord: true);
        CalibrationStatusText.Text = "已确认开局";
        suppressHint = false;
        RenderBoard();
        if (selectedWindow != IntPtr.Zero)
        {
            windowStateTimer.Start();
            if (ScreenTools.IsMinimized(selectedWindow))
                minimizedPaused = true;
            else
                timer.Start();
        }
        SetStatus(WithSaveWarning("棋盘已重置为标准开局，正在计算推荐。", saveWarning), timer.IsEnabled);
        if (!minimizedPaused)
            Recommend((char[])lastBoard.Clone());
    }

    private void NewGame_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new NewGameConfirmDialog { Owner = this };
        if (dialog.ShowDialog() != true)
            return;

        StartNewGame();
    }

    private void StartNewGame()
    {
        boardScanDiagnostics.Write(
            "new-game-request",
            $"windowSelected={selectedWindow != IntPtr.Zero} timerWasEnabled={timer.IsEnabled}");
        string? savedPositionWarning = null;
        try
        {
            positionRecordStore.Clear();
            savedPosition = null;
            positionRecordError = null;
        }
        catch (Exception ex) when (IsPositionRecordException(ex))
        {
            savedPosition = null;
            positionRecordError = ex.Message;
            savedPositionWarning = $"无法删除上次保存的校正记录：{ex.Message}";
        }

        ResetGameTrackingState(clearBoardRegion: true);
        newGameAwaitingPosition = true;
        sideToMove = 0;
        boardScanDiagnostics.Write(
            "new-game-reset",
            $"windowSelected={selectedWindow != IntPtr.Zero} areaCleared={boardArea is null} timerEnabled={timer.IsEnabled}");
        RenderBoard(new char[90]);
        PieceCountText.Text = "正在重新识别";
        MoveText.Text = "等待新棋盘";
        UpdateWinningChance(null);
        if (selectedWindow == IntPtr.Zero)
        {
            SetStatus(WithSaveWarning(
                "当前局面和校正已清除。请选择游戏窗口以重新识别开局或残局。",
                savedPositionWarning), false);
            return;
        }

        lastAutoScan = DateTime.MinValue;
        windowStateTimer.Start();
        if (ScreenTools.IsMinimized(selectedWindow))
        {
            minimizedPaused = true;
            SetStatus(WithSaveWarning(
                "当前局面和校正已清除；游戏窗口最小化，恢复窗口后将重新识别新棋盘。",
                savedPositionWarning), false);
            return;
        }

        timer.Start();
        SetStatus(WithSaveWarning(
            "当前对局、识别历史和校正已清除，正在重新识别新棋盘；稳定局面后可选择“到我走”。",
            savedPositionWarning), true);
    }

    private void MyTurn_Click(object sender, RoutedEventArgs e)
    {
        if (correctionBoard is not null)
        {
            SaveConfirmedBoard(
                allowRuleInvalid: true, sideToMoveAfterConfirmation: OurSide);
            return;
        }

        InvalidateAnalysis();
        recommendationFailureBoard = null;
        recommendationFailureSideToMove = 0;
        sideToMove = OurSide;
        string? saveWarning = null;
        var currentBoard = correctionBoard ?? lastBoard;
        if (manuallyConfirmedBoard is not null && currentBoard is not null &&
            manuallyConfirmedBoard.SequenceEqual(currentBoard))
            saveWarning = RecordTrustedPositionNode(
                currentBoard, OurSide, refreshSavedRecord: true);
        suppressHint = false;
        if (lastBoard is not null && !XiangqiEngine.IsValidPosition(lastBoard))
        {
            currentHint = null;
            hintOverlay.Clear();
            MoveText.Text = "局面不可分析";
            SetStatus(WithSaveWarning(
                $"已设为轮到己方，但当前确认棋盘不符合规则：{XiangqiEngine.GetPositionValidationError(lastBoard)} 请继续校正棋子。",
                saveWarning), timer.IsEnabled);
            return;
        }
        if (lastBoard is not null)
        {
            SetStatus(WithSaveWarning("已设为轮到己方，正在计算推荐…", saveWarning), timer.IsEnabled);
            Recommend((char[])lastBoard.Clone());
        }
        else
        {
            currentHint = null;
            hintOverlay.Clear();
            MoveText.Text = "等待棋盘识别";
            SetStatus(WithSaveWarning("已设为轮到己方；识别到有效棋盘后将自动给出建议。", saveWarning), timer.IsEnabled);
        }
    }

    private void CompleteCorrection_Click(object sender, RoutedEventArgs e) =>
        SaveConfirmedBoard(allowRuleInvalid: true, allowUnresolvedSquares: true);

    private void SaveConfirmedBoard(
        bool allowRuleInvalid,
        int? sideToMoveAfterConfirmation = null,
        bool allowUnresolvedSquares = false)
    {
        var position = correctionBoard ?? lastBoard;
        if (position is null)
        {
            SetStatus("当前没有可确认的棋盘；请先选择窗口并完成棋盘识别。", false);
            return;
        }
        var unresolvedSquares = new HashSet<int>(inferredSquares);
        unresolvedSquares.UnionWith(correctionConflictSquares);
        if (unresolvedSquares.Count > 0 && !allowUnresolvedSquares)
        {
            SetStatus($"仍有 {unresolvedSquares.Count} 格待校正；逐格修正后再确认棋盘。", true);
            return;
        }
        var isRuleValid = XiangqiEngine.IsValidPosition(position);
        if (!isRuleValid && !allowRuleInvalid)
        {
            SetStatus($"当前局面不符合象棋规则：{XiangqiEngine.GetPositionValidationError(position)} 请先校正后再确认。",
                true);
            return;
        }

        var completedCorrectionCount = manualCorrectionCount;
        sideToMove = sideToMoveAfterConfirmation ?? sideToMove;
        newGameAwaitingPosition = false;
        InvalidateAnalysis();
        recommendationFailureBoard = null;
        recommendationFailureSideToMove = 0;
        automaticRecoveryPending = false;
        automaticRecoveryUnresolvedFrames = 0;
        captureVisualConfirmationFrames = 0;
        var recognitionSampleStatus = SaveRecognitionSamples((char[])position.Clone());
        var recognitionSampleNote = recognitionSampleStatus.Length == 0
            ? string.Empty
            : $" {recognitionSampleStatus}";
        var saveWarning = RecordTrustedPositionNode(
            position, sideToMove, refreshSavedRecord: true);
        var forcedConfirmationNote = allowRuleInvalid && unresolvedSquares.Count > 0
            ? $"（已强制确认 {unresolvedSquares.Count} 处待核对格）"
            : string.Empty;
        calibrationComparisonPending = false;
        manuallyConfirmedPositionIsRuleInvalid = !isRuleValid;
        CalibrationStatusText.Text = completedCorrectionCount > 0
            ? $"已校正 · {completedCorrectionCount} 格"
            : "棋盘已校正";
        lastBoard = (char[])position.Clone();
        correctionBoard = null;
        correctionConflictSquares.Clear();
        pendingBoard = null;
        pendingCount = 0;
        Array.Clear(manualEdits);
        Array.Clear(manualPieces);
        inferredSquares.Clear();
        currentHint = null;
        hintOverlay.Clear();
        allowResync = false;
        positionRecoveryDiagnostic = null;
        ResetObservationContinuity();
        BoardCanvas.IsHitTestVisible = true;
        suppressHint = !isRuleValid || sideToMove != OurSide;
        PieceCountText.Text = $"{position.Count(piece => piece != '\0')} 枚棋子 · 手动确认";
        RenderBoard(position, inferredSquares);
        FinishManualCorrection();

        if (!isRuleValid)
        {
            MoveText.Text = "已完成校正 · 暂无推荐";
            SetStatus(WithSaveWarning(
                $"已完成校正并记录当前棋盘{forcedConfirmationNote}；识别标记已清除，规则违规棋子仍以红圈标出。{XiangqiEngine.GetPositionValidationError(position)} 暂不计算建议，可继续手动校正。{recognitionSampleNote}",
                saveWarning), timer.IsEnabled);
            return;
        }

        if (sideToMove == OurSide)
        {
            SetStatus(WithSaveWarning(completedCorrectionCount > 0
                    ? $"已完成 {completedCorrectionCount} 格校正并确认全部棋子{forcedConfirmationNote}；正在恢复分析与走法动画。{recognitionSampleNote}"
                    : $"已校正并确认全部棋子{forcedConfirmationNote}；后续识别将以此为准，并更新分析与走法动画。{recognitionSampleNote}",
                saveWarning), timer.IsEnabled);
            Recommend((char[])position.Clone());
        }
        else if (sideToMove == -1)
        {
            MoveText.Text = "等待对方行棋";
            SetStatus(WithSaveWarning(
                $"已完成校正并确认棋盘{forcedConfirmationNote}；当前轮到对方。{recognitionSampleNote}",
                saveWarning), timer.IsEnabled);
            AnalyzeCurrentWinProbability((char[])position.Clone(), sideToMove);
        }
        else
        {
            MoveText.Text = "棋盘已确认 · 轮到方待选择";
            SetStatus(WithSaveWarning(
                $"已完成校正并通过棋规校验{forcedConfirmationNote}；这不是识别错误，静态棋盘无法判断下一方。若现在轮到己方请点击“到我走”；若应由对方走，请保持监控并等待其合法落子，助手会据此自动推断。{recognitionSampleNote}",
                saveWarning), timer.IsEnabled);
        }
    }

    private void UseLastCorrection_Click(object sender, RoutedEventArgs e)
    {
        RestoreSavedCalibrationForComparison();
        RestoreSavedTrustedHistory();
        var trustedNode = LatestTrustedPositionNode;
        var trustedBoard = trustedNode?.Board ?? manuallyConfirmedBoard ??
            (savedPosition is null ? lastBoard : PositionRecordStore.DecodeBoard(savedPosition.Board));
        if (trustedBoard is null)
        {
            SetStatus("还没有可信校正记录；请先校正棋盘，之后可随时使用上次校正。", timer.IsEnabled);
            return;
        }

        var calibrated = (char[])trustedBoard.Clone();
        var calibratedSideToMove = trustedNode?.SideToMove ??
            (manuallyConfirmedBoard is not null
                ? manuallyConfirmedSideToMove
                : savedPosition?.SideToMove ?? sideToMove);
        if (calibratedSideToMove == 0)
            calibratedSideToMove = InferSideToMoveFromTrustedHistory(trustedBoard);
        var trustedSideToMove = calibratedSideToMove;
        var hasRecentObservation = latestObservedBoard is not null &&
                                   DateTime.UtcNow - latestObservationAt <= TimeSpan.FromSeconds(5);
        var calibratedBottomSideIsBlack =
            trustedNode is not null || manuallyConfirmedBoard is not null
                ? bottomIsBlack
                : savedPosition?.BottomSideIsBlack ?? bottomIsBlack;
        var usedLatestObservation = false;
        positionRecoveryDiagnostic = null;
        if (XiangqiEngine.IsValidPosition(calibrated) &&
            latestObservedBoard is not null && latestObservedOccupancy is not null &&
            DateTime.UtcNow - latestObservationAt <= TimeSpan.FromSeconds(5))
        {
            var uncertainSquares = latestObservedUncertainSquares.ToHashSet();
            uncertainSquares.UnionWith(
                FindStaleCaptureSquares(trustedBoard, latestObservedBoard, latestObservedOccupancy));

            if (XiangqiEngine.TryTrackPositionFromObservationWithDiagnostics(
                    trustedBoard, latestObservedBoard, latestObservedOccupancy,
                    out var tracked, out var trackedSide, out _, out var trackingFailure, uncertainSquares,
                    calibratedSideToMove, true, latestObservedPieceScores))
            {
                positionRecoveryDiagnostic = null;
                calibrated = tracked;
                usedLatestObservation = true;
                if (trackedSide is 1 or -1)
                    calibratedSideToMove = -trackedSide;
            }
            else if (uncertainSquares.Count > 0 &&
                     XiangqiEngine.TryInferLegalMoveFromPartialPosition(
                         trustedBoard, latestObservedBoard, latestObservedOccupancy, uncertainSquares,
                         out var inferred, out var inferredSide, out _,
                         calibratedSideToMove))
            {
                positionRecoveryDiagnostic = null;
                calibrated = inferred;
                calibratedSideToMove = -inferredSide;
                usedLatestObservation = true;
            }
            else if (TryTrackFromTrustedHistory(
                         latestObservedBoard, latestObservedOccupancy, uncertainSquares,
                         out var recovered, out var recoveredSideToMove))
            {
                positionRecoveryDiagnostic = null;
                calibrated = recovered;
                calibratedSideToMove = recoveredSideToMove;
                usedLatestObservation = true;
            }
            else
                positionRecoveryDiagnostic = DescribeTrackingFailure(trackingFailure);
        }
        else if (!hasRecentObservation)
            positionRecoveryDiagnostic = "尚无 5 秒内的清晰画面";

        if (usedLatestObservation &&
            latestObservedBoard is not null &&
            latestObservedOccupancy is not null &&
            !XiangqiEngine.IsCaptureObservationVisuallyConfirmed(
                trustedBoard, latestObservedBoard, latestObservedOccupancy,
                latestObservedPieceScores, allowUniqueCaptureInference: true))
        {
            calibrated = (char[])trustedBoard.Clone();
            calibratedSideToMove = trustedSideToMove;
            usedLatestObservation = false;
            positionRecoveryDiagnostic = "检测到吃子目标仍缺少清晰视觉证据，等待增量识别确认";
        }

        automaticRecoveryPending = XiangqiEngine.IsValidPosition(calibrated);
        automaticRecoveryUnresolvedFrames = 0;
        captureVisualConfirmationFrames = 0;
        if (automaticRecoveryPending)
        {
            expeditePolling = true;
            timer.Interval = TimeSpan.FromMilliseconds(PendingPollingIntervalMilliseconds);
        }
        InvalidateAnalysis();
        recommendationFailureBoard = null;
        recommendationFailureSideToMove = 0;
        manualCorrectionCount = 0;
        lastBoard = (char[])calibrated.Clone();
        bottomIsBlack = calibratedBottomSideIsBlack;
        string? saveWarning = null;
        if (usedLatestObservation ||
            trustedNode is null && manuallyConfirmedBoard is null && savedPosition is null)
            saveWarning = RecordTrustedPositionNode(
                calibrated, calibratedSideToMove, refreshSavedRecord: usedLatestObservation);
        else
        {
            manuallyConfirmedBoard ??= (char[])trustedBoard.Clone();
            manuallyConfirmedSideToMove = calibratedSideToMove;
            sideToMove = calibratedSideToMove;
        }
        manuallyConfirmedPositionIsRuleInvalid = !XiangqiEngine.IsValidPosition(calibrated);
        calibrationComparisonPending = !manuallyConfirmedPositionIsRuleInvalid;
        sideToMove = calibratedSideToMove;
        CalibrationStatusText.Text = usedLatestObservation
            ? "已推断当前局面"
            : "正在比对当前棋盘";
        correctionBoard = null;
        pendingBoard = (char[])calibrated.Clone();
        pendingCount = 2;
        Array.Clear(manualEdits);
        Array.Clear(manualPieces);
        inferredSquares.Clear();
        currentHint = null;
        hintOverlay.Clear();
        allowResync = false;
        BoardCanvas.IsHitTestVisible = true;
        suppressHint = manuallyConfirmedPositionIsRuleInvalid ||
                       automaticRecoveryPending || sideToMove != OurSide;
        PieceCountText.Text = $"{calibrated.Count(piece => piece != '\0')} 枚棋子 · 使用可信校正";
        RenderBoard(calibrated, inferredSquares);
        FinishManualCorrection();

        if (manuallyConfirmedPositionIsRuleInvalid)
        {
            MoveText.Text = "已恢复校正 · 暂无推荐";
            SetStatus(WithSaveWarning(
                $"已恢复上次手动确认的棋盘并清除圈标；{XiangqiEngine.GetPositionValidationError(calibrated)} 暂不计算建议，可继续手动校正。",
                saveWarning),
                timer.IsEnabled);
            return;
        }

        if (automaticRecoveryPending)
        {
            MoveText.Text = "等待自动同步";
            SetStatus(WithSaveWarning(
                usedLatestObservation
                    ? "已按最近观测推断当前局面；正在基于可信局面检查变化格，确认新画面前不提供可能过期的走法。"
                    : "正在把当前棋盘与上次校正逐格比较，并按合法走法自动推断；此期间保留校正基准，不会把旧局面覆盖为当前结果。",
                saveWarning), timer.IsEnabled);
            return;
        }

        if (sideToMove == OurSide)
        {
            MoveText.Text = "正在更新推荐…";
            SetStatus(WithSaveWarning(usedLatestObservation
                ? "已按上次校正还原当前局面，正在更新推荐与动画。"
                : "当前画面无法可靠推断，已恢复上次可信棋盘并更新分析。", saveWarning), timer.IsEnabled);
            Recommend((char[])calibrated.Clone());
        }
        else if (sideToMove == -1)
        {
            MoveText.Text = "等待对方行棋";
            SetStatus(WithSaveWarning(usedLatestObservation
                ? "已按上次校正还原当前局面；当前轮到对方。"
                : "已恢复上次可信棋盘；当前轮到对方。", saveWarning), timer.IsEnabled);
        }
        else
        {
            MoveText.Text = "局面已校正 · 请设为到我走";
            SetStatus(WithSaveWarning("已应用上次可信校正；请点击“到我走”后继续。", saveWarning), timer.IsEnabled);
        }
    }

    private void RestoreManuallyConfirmedBoard()
    {
        if (manuallyConfirmedBoard is null)
            return;

        InvalidateAnalysis();
        var position = (char[])manuallyConfirmedBoard.Clone();
        lastBoard = position;
        correctionBoard = null;
        pendingBoard = (char[])position.Clone();
        pendingCount = 2;
        Array.Clear(manualEdits);
        Array.Clear(manualPieces);
        inferredSquares.Clear();
        currentHint = null;
        hintOverlay.Clear();
        sideToMove = manuallyConfirmedSideToMove;
        suppressHint = sideToMove != OurSide;
        BoardCanvas.IsHitTestVisible = true;
        RenderBoard(position, inferredSquares);
        FinishManualCorrection();

        if (sideToMove == OurSide)
        {
            SetStatus("已恢复到最新可信棋盘，正在重新计算己方推荐…", timer.IsEnabled);
            Recommend((char[])position.Clone());
        }
        else if (sideToMove == -1)
        {
            MoveText.Text = "等待对方行棋";
            SetStatus("已恢复到最新可信棋盘；当前轮到对方。", timer.IsEnabled);
        }
        else
        {
            MoveText.Text = "局面已恢复 · 请选择轮到方";
            SetStatus("已恢复到最新可信棋盘；请点击“到我走”继续。", timer.IsEnabled);
        }
    }

    private void WaitForManualConfirmation(char[] board)
    {
        if (!automaticRecoveryPending && ShouldCompareWithCalibration())
        {
            ShowCalibrationComparisonFallback(board);
            return;
        }

        if (manuallyConfirmedBoard is not null)
        {
            ShowTrustedPositionAwaitingReliableObservation(board);
            return;
        }

        if (!IsPositionStable(board))
        {
            ShowPendingPosition();
            return;
        }

        expeditePolling = true;
        correctionBoard = (char[])board.Clone();
        BoardCanvas.IsHitTestVisible = true;
        InvalidateAnalysis();
        currentHint = null;
        suppressHint = true;
        sideToMove = 0;
        hintOverlay.Clear();
        MoveText.Text = "局面待确认";
        RenderBoard(board, inferredSquares);
        SetStatus("当前画面无法从可信棋盘唯一推断；原确认基准已保留。请先手动修正棋子，核对无误后点击“完成校正”。", true);
    }

    private bool ShouldCompareWithCalibration() =>
        calibrationComparisonPending && manuallyConfirmedBoard is not null &&
        !manualEdits.Any(value => value);

    private void ShowCalibrationComparisonFallback(char[] observedBoard)
    {
        if (manuallyConfirmedBoard is null)
            return;

        if (XiangqiEngine.IsValidPosition(manuallyConfirmedBoard) &&
            !manualEdits.Any(value => value))
        {
            BeginAutomaticRecovery();
            ShowTrustedPositionAwaitingReliableObservation(observedBoard);
            return;
        }

        if (currentScanWasIncremental)
            expeditePolling = true;
        var trustedBoard = (char[])manuallyConfirmedBoard.Clone();
        inferredSquares.Clear();
        var observedOccupancy = latestObservedOccupancy ??
            observedBoard.Select(piece => piece != '\0').ToArray();
        var conflictSquares = FindPositionConflictSquares(trustedBoard, observedOccupancy);
        correctionConflictSquares.Clear();
        correctionConflictSquares.UnionWith(conflictSquares);
        correctionBoard = trustedBoard;
        pendingBoard = null;
        pendingCount = 0;
        InvalidateAnalysis();
        currentHint = null;
        suppressHint = true;
        sideToMove = 0;
        hintOverlay.Clear();
        BoardCanvas.IsHitTestVisible = true;
        PieceCountText.Text = $"{trustedBoard.Count(piece => piece != '\0')} 枚棋子 · 可信校正 · {conflictSquares.Count} 处待核对";
        MoveText.Text = "已按校正基准修正 · 待可靠识别";
        RenderBoard(trustedBoard, inferredSquares, conflictSquares);
        SetStatus($"监控期间已与上次校正逐格比对；发现 {conflictSquares.Count} 处待核对位置，已优先保留可信棋子。方框格可逐格手动修改；修正完所有标记后会保存并恢复监控。", true);
    }

    private void ShowTrustedCalibrationWaitingForBoard()
    {
        if (manuallyConfirmedBoard is null)
            return;

        var trustedBoard = (char[])manuallyConfirmedBoard.Clone();
        if (XiangqiEngine.IsValidPosition(trustedBoard) && !manualEdits.Any(value => value))
        {
            BeginAutomaticRecovery();
            expeditePolling = true;
            lastBoard = (char[])trustedBoard.Clone();
            correctionBoard = (char[])trustedBoard.Clone();
            pendingBoard = null;
            pendingCount = 0;
            inferredSquares.Clear();
            correctionConflictSquares.Clear();
            InvalidateAnalysis();
            currentHint = null;
            suppressHint = true;
            hintOverlay.Clear();
            BoardCanvas.IsHitTestVisible = false;
            PieceCountText.Text = $"{trustedBoard.Count(piece => piece != '\0')} 枚棋子 · 等待自动识别";
            MoveText.Text = "等待可靠棋盘";
            RenderBoard(trustedBoard);
            timer.Interval = TimeSpan.FromMilliseconds(PendingPollingIntervalMilliseconds);
            SetStatus("暂未识别到完整棋盘；已保留可信局面并加快自动重扫，无需手动调整。", true);
            return;
        }

        correctionBoard = trustedBoard;
        pendingBoard = null;
        pendingCount = 0;
        inferredSquares.Clear();
        correctionConflictSquares.Clear();
        InvalidateAnalysis();
        currentHint = null;
        suppressHint = true;
        hintOverlay.Clear();
        BoardCanvas.IsHitTestVisible = true;
        PieceCountText.Text = $"{trustedBoard.Count(piece => piece != '\0')} 枚棋子 · 保留可信校正";
        MoveText.Text = "等待可靠棋盘";
        RenderBoard(trustedBoard);
        SetStatus("尚未识别到可靠棋盘；已保留上次校正。可在确认画面后直接点击棋盘手动校正，或等待后续画面。", true);
    }

    private void ShowTrustedPositionAwaitingReliableObservation(char[] observedBoard)
    {
        if (manuallyConfirmedBoard is null)
            return;

        expeditePolling = true;
        var trustedBoard = (char[])manuallyConfirmedBoard.Clone();
        lastBoard = (char[])trustedBoard.Clone();
        if (!automaticRecoveryPending && !manualEdits.Any(value => value) &&
            XiangqiEngine.IsValidPosition(trustedBoard))
            BeginAutomaticRecovery();
        if (automaticRecoveryPending)
        {
            var recoveryOccupancy = latestObservedOccupancy ??
                observedBoard.Select(piece => piece != '\0').ToArray();
            var recoveryUncertainSquares = latestObservedUncertainSquares.ToHashSet();
            var recoveryConflicts = FindPositionConflictSquares(trustedBoard, recoveryOccupancy);
            var preview = BuildClosestObservationPreview(
                trustedBoard, observedBoard, recoveryOccupancy, recoveryUncertainSquares);
            for (var square = 0; square < preview.Length; square++)
                if (preview[square] != trustedBoard[square])
                    recoveryConflicts.Add(square);
            recoveryUncertainSquares.IntersectWith(recoveryConflicts);
            if (preview.All(piece => piece == '\0') &&
                XiangqiEngine.IsValidPosition(trustedBoard))
            {
                automaticRecoveryUnresolvedFrames = 0;
                ShowTrustedCalibrationWaitingForBoard();
                return;
            }
            automaticRecoveryUnresolvedFrames++;
            if (automaticRecoveryUnresolvedFrames >= AutomaticRecoveryManualFallbackFrames)
            {
                automaticRecoveryPending = false;
                automaticRecoveryUnresolvedFrames = 0;
                PauseAnalysisForUnreliableObservation();
                correctionBoard = (char[])preview.Clone();
                correctionConflictSquares.Clear();
                correctionConflictSquares.UnionWith(recoveryConflicts);
                inferredSquares.Clear();
                inferredSquares.UnionWith(recoveryUncertainSquares);
                manualCorrectionCount = 0;
                BoardCanvas.IsHitTestVisible = true;
                CalibrationStatusText.Text = "识别待核对";
                PieceCountText.Text =
                    $"{preview.Count(piece => piece != '\0')} 枚棋子 · 自动复核未能唯一确定";
                MoveText.Text = "待手动核对 · 自动识别仍在尝试";
                RenderBoard(preview, inferredSquares, correctionConflictSquares);
                SetStatus(
                    $"连续 {AutomaticRecoveryManualFallbackFrames} 次复核仍无法唯一确定走法；橙色标记处已开放手动修正。修改棋子后点击“完成校正”即可继续，可信基准仍保留。",
                    true);
                return;
            }
            pendingBoard = null;
            pendingCount = 0;
            correctionBoard = (char[])preview.Clone();
            correctionConflictSquares.Clear();
            inferredSquares.Clear();
            inferredSquares.UnionWith(recoveryUncertainSquares);
            if (!suppressHint || currentHint is not null || thinking)
                InvalidateAnalysis();
            currentHint = null;
            suppressHint = true;
            hintOverlay.Clear();
            BoardCanvas.IsHitTestVisible = false;
            PieceCountText.Text =
                $"{preview.Count(piece => piece != '\0')} 枚棋子 · 对照中 · {recoveryConflicts.Count} 处变化";
            MoveText.Text = "等待自动同步";
            RenderBoard(preview, inferredSquares, recoveryConflicts);
            timer.Interval = TimeSpan.FromMilliseconds(PendingPollingIntervalMilliseconds);
            var detail = positionRecoveryDiagnostic is null
                ? string.Empty
                : $"（{positionRecoveryDiagnostic}）";
            SetStatus($"正在对比当前识别和上次可信棋盘{detail}；预览仅显示检测到的变化格，静止棋子保留原校正。系统会继续按合法走法自动复核，不要求立即手动调整。", true);
            return;
        }

        inferredSquares.Clear();
        var observedOccupancy = latestObservedOccupancy ??
            observedBoard.Select(piece => piece != '\0').ToArray();
        var conflictSquares = FindPositionConflictSquares(trustedBoard, observedOccupancy);
        var candidateBoard = (char[])observedBoard.Clone();
        var uncertainSquares = latestObservedUncertainSquares.ToHashSet();
        for (var square = 0; square < candidateBoard.Length; square++)
            if ((trustedBoard[square] != '\0') == observedOccupancy[square] ||
                uncertainSquares.Contains(square))
                candidateBoard[square] = trustedBoard[square];

        if (!IsPositionStable(candidateBoard))
        {
            ShowPendingPosition();
            return;
        }

        correctionConflictSquares.Clear();
        correctionConflictSquares.UnionWith(conflictSquares);

        correctionBoard = candidateBoard;
        InvalidateAnalysis();
        currentHint = null;
        suppressHint = true;
        hintOverlay.Clear();
        BoardCanvas.IsHitTestVisible = true;
        PieceCountText.Text =
            $"{candidateBoard.Count(piece => piece != '\0')} 枚棋子 · 待同步候选 · {conflictSquares.Count} 处待核对";
        MoveText.Text = "等待可靠局面";
        RenderBoard(candidateBoard, inferredSquares, conflictSquares);
        var fallbackDetail = positionRecoveryDiagnostic is null
            ? string.Empty
            : $"（{positionRecoveryDiagnostic}）";
        SetStatus($"当前画面无法从已校正局面唯一还原{fallbackDetail}；未变化格保留可信棋子，仅预览变化格候选，并标出 {conflictSquares.Count} 个变化/待核对格。程序将继续基于可信局面增量识别；可逐格修正，或确认候选确实正确后点击“完成校正”作为新基准。",
            true);
    }

    private static string DescribeTrackingFailure(PositionTrackingFailureReason reason) =>
        reason switch
        {
            PositionTrackingFailureReason.InvalidObservation => "识别输入无效",
            PositionTrackingFailureReason.NoLegalPath => "未找到合法还原路径",
            PositionTrackingFailureReason.AmbiguousLegalPath => "多个合法路径与画面匹配",
            PositionTrackingFailureReason.SearchLimitReached =>
                $"多步合法路径候选超过 {XiangqiEngine.PositionRecoverySearchNodeLimit:N0} 个搜索节点安全上限（不是棋盘格数）；本次不强行猜测，继续复核当前画面",
            _ => "尚未完成棋局推断"
        };

    private static string DescribeRookHorseConfidence(BoardReadResult result)
    {
        var board = result.Board;
        if (board is null)
            return string.Empty;

        var uncertainSquares = result.UncertainSquares.ToHashSet();
        var candidates = result.PieceScores
            .Where(pair => pair.Key is >= 0 and < 90 &&
                           board[pair.Key] != '\0' &&
                           pair.Value.ContainsKey(char.IsUpper(board[pair.Key]) ? 'R' : 'r') &&
                           pair.Value.ContainsKey(char.IsUpper(board[pair.Key]) ? 'H' : 'h'))
            .Select(pair =>
            {
                var selected = board[pair.Key];
                var rook = char.IsUpper(selected) ? 'R' : 'r';
                var horse = char.IsUpper(selected) ? 'H' : 'h';
                var rookScore = pair.Value[rook];
                var horseScore = pair.Value[horse];
                var visualBest = rookScore <= horseScore ? rook : horse;
                return (
                    Square: pair.Key,
                    Selected: selected,
                    VisualBest: visualBest,
                    RookScore: rookScore,
                    HorseScore: horseScore,
                    Uncertain: uncertainSquares.Contains(pair.Key));
            })
            .OrderBy(candidate => Math.Abs(candidate.RookScore - candidate.HorseScore))
            .Take(8)
            .Select(candidate =>
                $"{candidate.Square}:{candidate.Selected}>{candidate.VisualBest}" +
                $"(R={candidate.RookScore.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}," +
                $"H={candidate.HorseScore.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}," +
                $"uncertain={candidate.Uncertain})");
        return $"uncertain=[{string.Join(",", result.UncertainSquares.Take(20))}] " +
               $"rookHorse=[{string.Join(";", candidates)}]";
    }

    private void ClearHint_Click(object sender, RoutedEventArgs e)
    {
        InvalidateAnalysis();
        currentHint = null;
        suppressHint = true;
        hintOverlay.Clear();
        MoveText.Text = "提示已清除";
    }

    private void AssistantTopmost_Changed(object sender, RoutedEventArgs e)
    {
        var isTopmost = AssistantTopmostCheckBox.IsChecked == true;
        Topmost = isTopmost;
        hintOverlay.SetTopmost(isTopmost);
    }

    private void AnalysisFontSizeSelector_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.ToggleButton button ||
            !int.TryParse(button.Tag?.ToString(), out var selectedFontSize) ||
            selectedFontSize is not (11 or 15 or 20))
        {
            SetStatus("无法应用显示字号：选项无效。", false);
            return;
        }

        if (selectedFontSize == analysisFontSize)
        {
            ApplyAnalysisFontSize(analysisFontSize);
            return;
        }

        try
        {
            engineSettingsStore.Save(
                pikafishExecutablePath,
                thinkingTimeSeconds,
                cleanupBeforeStartup,
                selectedFontSize);
        }
        catch (Exception ex) when (IsEngineSettingsException(ex) ||
                                   ex is ArgumentException or NotSupportedException)
        {
            ApplyAnalysisFontSize(analysisFontSize);
            SetStatus($"无法保存显示字号设置：{ex.Message}", timer.IsEnabled);
            return;
        }

        analysisFontSize = selectedFontSize;
        ApplyAnalysisFontSize(analysisFontSize);
    }

    private void ApplyAnalysisFontSize(int fontSize)
    {
        StatusText.FontSize = fontSize;
        StatusText.LineHeight = fontSize + 6;
        MoveText.FontSize = fontSize + 1;
        SmallAnalysisFontButton.IsChecked = fontSize == 11;
        MediumAnalysisFontButton.IsChecked = fontSize == 15;
        LargeAnalysisFontButton.IsChecked = fontSize == 20;
    }

    private void ThinkingTimeSlider_ValueChanged(
        object sender,
        RoutedPropertyChangedEventArgs<double> e)
    {
        if (ThinkingTimeValue is null || ThinkingTimeSlider is null)
            return;

        var selectedSeconds = (int)Math.Round(e.NewValue);
        UpdateThinkingTimeDisplay(selectedSeconds);
        if (!thinkingTimeSettingInitialized || selectedSeconds == thinkingTimeSeconds)
            return;

        try
        {
            engineSettingsStore.Save(
                pikafishExecutablePath,
                selectedSeconds,
                cleanupBeforeStartup,
                analysisFontSize);
        }
        catch (Exception ex) when (IsEngineSettingsException(ex) ||
                                   ex is ArgumentException or NotSupportedException)
        {
            ThinkingTimeSlider.Value = thinkingTimeSeconds;
            SetStatus($"无法保存思考时间设置：{ex.Message}", false);
            return;
        }

        var restartRecommendation = thinking;
        var shouldRecommend = !restartRecommendation &&
                              lastBoard is not null &&
                              sideToMove == OurSide &&
                              !suppressHint &&
                              !minimizedPaused &&
                              !manualPaused &&
                              correctionBoard is null;
        thinkingTimeSeconds = selectedSeconds;
        if (restartRecommendation)
            InvalidateAnalysis();
        else if (shouldRecommend)
            Recommend((char[])lastBoard!.Clone());
        else
            SetStatus($"推荐思考上限已设为 {selectedSeconds} 秒。", timer.IsEnabled);
    }

    private void UpdateThinkingTimeDisplay(int seconds)
    {
        ThinkingTimeValue.Text = GetThinkingTimeDisplayText(seconds);
    }

    private void StartupCleanup_Changed(object sender, RoutedEventArgs e)
    {
        if (!cleanupBeforeStartupSettingInitialized || StartupCleanupCheckBox is null)
            return;

        var selected = StartupCleanupCheckBox.IsChecked == true;
        if (selected == cleanupBeforeStartup)
            return;

        try
        {
            engineSettingsStore.Save(
                pikafishExecutablePath,
                thinkingTimeSeconds,
                selected,
                analysisFontSize);
        }
        catch (Exception ex) when (IsEngineSettingsException(ex) ||
                                   ex is ArgumentException or NotSupportedException)
        {
            StartupCleanupCheckBox.IsChecked = cleanupBeforeStartup;
            SetStatus($"无法保存启动前清理设置：{ex.Message}", timer.IsEnabled);
            return;
        }

        cleanupBeforeStartup = selected;
        SetStatus(
            selected ? "已开启启动前清理：启动时清理超过 2 天的缓存文件。" : "已关闭启动前清理。",
            timer.IsEnabled);
    }

    internal static string GetThinkingTimeDisplayText(int seconds)
    {
        if (seconds is < EngineSettingsStore.MinimumThinkingTimeSeconds or >
            EngineSettingsStore.MaximumThinkingTimeSeconds)
            throw new ArgumentOutOfRangeException(nameof(seconds));

        var mode = seconds switch
        {
            < 5 => "快速思考",
            > 5 => "深度思考",
            _ => "标准思考"
        };
        return $"{mode} · {seconds}秒";
    }

    internal static bool CanAutoConfirmInitialBoard(
        char[] board,
        IReadOnlyCollection<int> uncertainSquares,
        bool isExactStandardOpening) =>
        isExactStandardOpening &&
        uncertainSquares.Count == 0 &&
        XiangqiEngine.IsValidPosition(board) &&
        board.AsSpan().SequenceEqual(XiangqiEngine.StartingPosition());

    private string PieceLabel(char piece)
    {
        var red = bottomIsBlack ? "将士象马车炮卒" : "帅仕相马车炮兵";
        var black = bottomIsBlack ? "帅仕相马车炮兵" : "将士象马车炮卒";
        const string types = "KAEHRCP";
        var index = types.IndexOf(char.ToUpperInvariant(piece));
        if (index < 0) return "?";
        return (char.IsUpper(piece) ? red : black)[index].ToString();
    }

    private void SetStatus(string message, bool live)
    {
        if (manualPaused && !timer.IsEnabled &&
            !message.Contains("监控已手动暂停", StringComparison.Ordinal) &&
            !message.Contains("恢复监控", StringComparison.Ordinal))
            message = $"{message}（监控已暂停，点击“恢复监控”继续）";
        else if (minimizedPaused && !timer.IsEnabled &&
                 !message.Contains("最小化", StringComparison.Ordinal))
            message = $"{message}（游戏窗口最小化，恢复窗口后继续识别）";

        if (positionRecordError is not null &&
            !message.Contains(positionRecordError, StringComparison.Ordinal))
            message = $"{message}（校正记录不可用：{positionRecordError}）";
        StatusText.Text = message;
        StatusText.ToolTip = message;
        UpdateRecognitionSummary();
        LiveStateText.Text = minimizedPaused
            ? "游戏已最小化"
            : manualPaused
                ? "手动暂停"
                : timer.IsEnabled
                    ? live ? "实时识别" : "需要检查"
                    : selectedWindow != IntPtr.Zero ? "已连接" : "待机";
        LiveIndicator.Fill = timer.IsEnabled
            ? new SolidColorBrush(live ? Color.FromRgb(56, 221, 243) : Color.FromRgb(240, 178, 80))
            : new SolidColorBrush(selectedWindow != IntPtr.Zero
                ? Color.FromRgb(240, 178, 80)
                : Color.FromRgb(113, 134, 154));
        MonitorButton.IsEnabled = terminalBoard is null;
        MonitorButton.ToolTip = terminalBoard is null
            ? "暂停或恢复当前棋局监控"
            : "已确认胜负；点击“新一局”开始下一局识别";
        MonitorButton.Content = terminalBoard is not null
            ? "✓  对局结束"
            : manualPaused
                ? "▶  恢复监控"
                : minimizedPaused
                    ? "⌛  等待窗口"
                    : timer.IsEnabled ? "Ⅱ  暂停监控" : "▶  恢复监控";
    }

    internal static string Coordinate(int square) => $"{(char)('a' + square % 9)}{10 - square / 9}";
}
