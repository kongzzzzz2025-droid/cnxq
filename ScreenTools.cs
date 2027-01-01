using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WpfPoint = System.Windows.Point;
using WpfRectangle = System.Windows.Shapes.Rectangle;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using System.Windows.Media.Animation;

namespace ChinaChessAssistant;

internal sealed record GameWindowEntry(IntPtr Handle, string Title);

internal static class ScreenTools
{
    private delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr handle, System.Text.StringBuilder text, int maxCount);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr handle, out NativeRect rect);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ClientToScreen(IntPtr handle, ref NativePoint point);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr handle);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr handle);
    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr handle, uint flags);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);
    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr handle, IntPtr deviceContext, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowStyle(IntPtr handle, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowStyle(IntPtr handle, int index, int style);
    [DllImport("user32.dll", EntryPoint = "SetWindowPos", SetLastError = true)]
    private static extern bool RefreshWindowFrame(IntPtr handle, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    public static void DisableMaximizeButton(IntPtr handle)
    {
        const int GwlStyle = -16;
        const int WsMaximizeBox = 0x00010000;
        const uint FrameChangedFlags = 0x0001 | 0x0002 | 0x0004 | 0x0020;
        var style = GetWindowStyle(handle, GwlStyle);
        if (SetWindowStyle(handle, GwlStyle, style & ~WsMaximizeBox) == 0)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        if (!RefreshWindowFrame(handle, IntPtr.Zero, 0, 0, 0, 0, FrameChangedFlags))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;

        public NativePoint(int x, int y) => (X, Y) = (x, y);
    }

    public static List<GameWindowEntry> FindWindows()
    {
        var result = new List<GameWindowEntry>();
        EnumWindows((handle, _) =>
        {
            if (!IsWindowVisible(handle)) return true;
            GetWindowThreadProcessId(handle, out var processId);
            if (processId == Environment.ProcessId) return true;
            var title = new System.Text.StringBuilder(512);
            if (GetWindowText(handle, title, title.Capacity) > 0 &&
                !string.IsNullOrWhiteSpace(title.ToString()))
                result.Add(new GameWindowEntry(handle, title.ToString()));
            return true;
        }, IntPtr.Zero);
        return result.OrderBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static Rect? GetBounds(IntPtr handle)
    {
        if (!GetWindowRect(handle, out var rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
            return null;
        return new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    public static Rect? GetClientBounds(IntPtr handle)
    {
        if (!GetClientRect(handle, out var rect) ||
            rect.Right <= rect.Left || rect.Bottom <= rect.Top)
            return null;

        var topLeft = new NativePoint(rect.Left, rect.Top);
        var bottomRight = new NativePoint(rect.Right, rect.Bottom);
        if (!ClientToScreen(handle, ref topLeft) || !ClientToScreen(handle, ref bottomRight))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return new Rect(
            topLeft.X, topLeft.Y,
            bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y);
    }

    internal static Rect ToRelativeArea(Rect screenArea, Rect bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
            throw new ArgumentException("The coordinate bounds must have positive dimensions.", nameof(bounds));
        return new Rect(
            (screenArea.Left - bounds.Left) / bounds.Width,
            (screenArea.Top - bounds.Top) / bounds.Height,
            screenArea.Width / bounds.Width,
            screenArea.Height / bounds.Height);
    }

    internal static Rect ToScreenArea(Rect relativeArea, Rect bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
            throw new ArgumentException("The coordinate bounds must have positive dimensions.", nameof(bounds));
        return new Rect(
            bounds.Left + relativeArea.Left * bounds.Width,
            bounds.Top + relativeArea.Top * bounds.Height,
            relativeArea.Width * bounds.Width,
            relativeArea.Height * bounds.Height);
    }

    public static bool IsMinimized(IntPtr handle) => IsIconic(handle);

    public static bool IsForegroundWindow(IntPtr handle)
    {
        var foregroundWindow = GetForegroundWindow();
        if (foregroundWindow == IntPtr.Zero)
            return false;

        var targetRoot = GetAncestor(handle, 2);
        if (targetRoot == IntPtr.Zero)
            targetRoot = handle;
        var foregroundRoot = GetAncestor(foregroundWindow, 2);
        if (foregroundRoot == IntPtr.Zero)
            foregroundRoot = foregroundWindow;
        return foregroundRoot == targetRoot;
    }

    internal static System.Drawing.Rectangle GetClientCaptureRectangle(
        int width, int height, Rect? relativeArea)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "Capture dimensions must be positive.");
        if (relativeArea is not Rect area)
            return new System.Drawing.Rectangle(0, 0, width, height);

        var left = Math.Clamp((int)Math.Round(area.Left * width), 0, width - 1);
        var top = Math.Clamp((int)Math.Round(area.Top * height), 0, height - 1);
        var captureWidth = Math.Clamp((int)Math.Round(area.Width * width), 1, width - left);
        var captureHeight = Math.Clamp((int)Math.Round(area.Height * height), 1, height - top);
        return new System.Drawing.Rectangle(left, top, captureWidth, captureHeight);
    }

    public static bool IsObscured(IntPtr handle) => IsObscured(handle, null, IntPtr.Zero);

    internal static bool IsObscured(
        IntPtr handle,
        Rect? relativeRegion,
        IntPtr ignoredWindow = default)
    {
        var clientBounds = GetClientBounds(handle);
        if (clientBounds is null) return true;
        var region = relativeRegion is Rect relative
            ? Rect.Intersect(ToScreenArea(relative, clientBounds.Value), clientBounds.Value)
            : clientBounds.Value;
        if (region.IsEmpty || region.Width <= 0 || region.Height <= 0)
            return true;

        var targetRoot = GetAncestor(handle, 2);
        if (targetRoot == IntPtr.Zero) targetRoot = handle;

        foreach (var sample in GetObscurationSamplePoints(region))
        {
            var topWindow = WindowFromPoint(new NativePoint((int)sample.X, (int)sample.Y));
            if (topWindow == IntPtr.Zero) return true;
            if (topWindow == ignoredWindow && ignoredWindow != IntPtr.Zero)
                continue;
            GetWindowThreadProcessId(topWindow, out var topProcessId);
            if (topProcessId == Environment.ProcessId)
                continue;
            var topRoot = GetAncestor(topWindow, 2);
            if (topRoot == IntPtr.Zero) topRoot = topWindow;
            if (topRoot != targetRoot) return true;
        }
        return false;
    }

    internal static WpfPoint[] GetObscurationSamplePoints(Rect region)
    {
        if (region.IsEmpty || region.Width <= 0 || region.Height <= 0)
            return Array.Empty<WpfPoint>();

        const int sampleCount = 7;
        var points = new WpfPoint[sampleCount * sampleCount];
        var index = 0;
        for (var y = 1; y <= sampleCount; y++)
        for (var x = 1; x <= sampleCount; x++)
            points[index++] = new WpfPoint(
                region.Left + region.Width * x / (sampleCount + 1),
                region.Top + region.Height * y / (sampleCount + 1));
        return points;
    }

    public static double GetDpiScale(IntPtr handle)
    {
        var dpi = GetDpiForWindow(handle);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    public static BitmapSource CaptureVisibleClientArea(
        IntPtr handle,
        IntPtr ignoredWindow = default,
        bool allowPartialWindowObscuration = false,
        Action? beforeVisibleCapture = null,
        Action? afterVisibleCapture = null,
        Action<string>? captureDiagnostic = null)
    {
        var bounds = GetClientBounds(handle) ?? throw new InvalidOperationException("The selected game window client area is no longer available.");
        if (!allowPartialWindowObscuration && IsObscured(handle, null, ignoredWindow))
            throw new WindowObscuredException("目标游戏窗口被其他窗口遮挡，已保留上次识别结果，避免读取覆盖窗口。");
        using var bitmap = new System.Drawing.Bitmap((int)bounds.Width, (int)bounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
        {
            try
            {
                beforeVisibleCapture?.Invoke();
                captureDiagnostic?.Invoke("visible-copy-start");
                graphics.CopyFromScreen((int)bounds.Left, (int)bounds.Top, 0, 0,
                    new System.Drawing.Size(bitmap.Width, bitmap.Height));
                captureDiagnostic?.Invoke("visible-copy-complete");
            }
            finally
            {
                if (beforeVisibleCapture is not null)
                    afterVisibleCapture?.Invoke();
            }
        }
        if (!allowPartialWindowObscuration && IsObscured(handle, null, ignoredWindow))
            throw new WindowObscuredException("目标游戏窗口在截图期间被遮挡，已丢弃截图以避免错误识别。");
        return ToBitmapSource(bitmap);
    }

    public static BitmapSource CaptureClientArea(
        IntPtr handle,
        Rect? relativeArea = null,
        IntPtr ignoredWindow = default,
        bool allowPartialWindowObscuration = false,
        Action? beforeVisibleCapture = null,
        Action? afterVisibleCapture = null,
        Action<string>? captureDiagnostic = null)
    {
        var bounds = GetClientBounds(handle)
            ?? throw new InvalidOperationException("The selected game window client area is no longer available.");
        if (relativeArea.HasValue && IsObscured(handle, relativeArea, ignoredWindow))
            throw new WindowObscuredException(
                "目标棋盘区域被其他窗口遮挡；已保留可信局面并暂停更新，移开遮挡后会自动继续。");

        if (IsForegroundWindow(handle))
        {
            var captureRegion = GetClientCaptureRectangle(
                (int)bounds.Width, (int)bounds.Height, relativeArea);
            using var visibleBitmap = new System.Drawing.Bitmap(
                captureRegion.Width,
                captureRegion.Height,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var graphics = System.Drawing.Graphics.FromImage(visibleBitmap))
            {
                try
                {
                    beforeVisibleCapture?.Invoke();
                    captureDiagnostic?.Invoke("foreground-copy-start");
                    graphics.CopyFromScreen(
                        (int)bounds.Left + captureRegion.X,
                        (int)bounds.Top + captureRegion.Y,
                        0,
                        0,
                        new System.Drawing.Size(captureRegion.Width, captureRegion.Height));
                    captureDiagnostic?.Invoke("foreground-copy-complete");
                }
                finally
                {
                    if (beforeVisibleCapture is not null)
                        afterVisibleCapture?.Invoke();
                }
            }

            if ((!allowPartialWindowObscuration || relativeArea.HasValue) &&
                IsObscured(handle, relativeArea, ignoredWindow))
                throw new WindowObscuredException(
                    "目标游戏窗口在截图期间被遮挡，已丢弃截图以避免错误识别。");
            return ToBitmapSource(visibleBitmap);
        }

        using var bitmap = new System.Drawing.Bitmap(
            (int)bounds.Width, (int)bounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var rendered = false;
        var usablePrintWindow = false;
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
        {
            var deviceContext = graphics.GetHdc();
            try
            {
                rendered = PrintWindow(handle, deviceContext, 1 | 2);
            }
            finally
            {
                graphics.ReleaseHdc(deviceContext);
            }

            usablePrintWindow = rendered && !IsMostlyBlank(bitmap);
            captureDiagnostic?.Invoke(
                $"print-window rendered={rendered} usable={usablePrintWindow} size={bitmap.Width}x{bitmap.Height}");
            if (!usablePrintWindow)
            {
                if ((!allowPartialWindowObscuration || relativeArea.HasValue) &&
                    IsObscured(handle, relativeArea, ignoredWindow))
                    throw new WindowObscuredException(
                        "目标游戏窗口被其他窗口遮挡，且无法直接读取窗口内容；已保留上次局面。请切到游戏前台或移开覆盖窗口。");
                try
                {
                    beforeVisibleCapture?.Invoke();
                    captureDiagnostic?.Invoke("screen-copy-start");
                    graphics.CopyFromScreen((int)bounds.Left, (int)bounds.Top, 0, 0,
                        new System.Drawing.Size(bitmap.Width, bitmap.Height));
                    captureDiagnostic?.Invoke("screen-copy-complete");
                }
                finally
                {
                    if (beforeVisibleCapture is not null)
                        afterVisibleCapture?.Invoke();
                }
                if ((!allowPartialWindowObscuration || relativeArea.HasValue) &&
                    IsObscured(handle, relativeArea, ignoredWindow))
                    throw new WindowObscuredException(
                        "目标游戏窗口在截图期间被遮挡，已丢弃截图以避免错误识别。");
            }
        }
        if (usablePrintWindow && relativeArea.HasValue &&
            IsObscured(handle, relativeArea, ignoredWindow))
            throw new WindowObscuredException(
                "棋盘区域在后台读取期间被其他窗口遮挡；已保留可信局面并暂停更新。");

        System.Drawing.Bitmap output = bitmap;
        if (relativeArea is Rect area)
        {
            var left = Math.Clamp((int)Math.Round(area.Left * bitmap.Width), 0, bitmap.Width - 1);
            var top = Math.Clamp((int)Math.Round(area.Top * bitmap.Height), 0, bitmap.Height - 1);
            var width = Math.Clamp((int)Math.Round(area.Width * bitmap.Width), 1, bitmap.Width - left);
            var height = Math.Clamp((int)Math.Round(area.Height * bitmap.Height), 1, bitmap.Height - top);
            output = bitmap.Clone(new System.Drawing.Rectangle(left, top, width, height), bitmap.PixelFormat);
        }

        try
        {
            return ToBitmapSource(output);
        }
        finally
        {
            if (!ReferenceEquals(output, bitmap))
                output.Dispose();
        }
    }

    private static BitmapSource ToBitmapSource(System.Drawing.Bitmap bitmap)
    {
        var handle = bitmap.GetHbitmap();
        try
        {
            var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                handle, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DeleteObject(handle);
        }
    }

    private static bool IsMostlyBlank(System.Drawing.Bitmap bitmap)
    {
            var visibleSamples = 0;
            for (var y = bitmap.Height / 10; y < bitmap.Height; y += Math.Max(1, bitmap.Height / 8))
            for (var x = bitmap.Width / 10; x < bitmap.Width; x += Math.Max(1, bitmap.Width / 8))
            {
                var color = bitmap.GetPixel(x, y);
                if (color.R > 12 || color.G > 12 || color.B > 12)
                    visibleSamples++;
            }
            return visibleSamples < 14;
    }
}

internal sealed class WindowObscuredException(string message) : InvalidOperationException(message);

internal sealed class RegionSelectorWindow : Window
{
    private readonly Canvas canvas = new();
    private readonly Rect screenBounds;
    private WpfPoint start;
    private WpfPoint end;
    private WpfRectangle? selection;
    private System.Windows.Interop.HwndSource? windowSource;
    private System.Windows.Interop.HwndSourceHook? windowHook;

    public event Action<Rect?>? SelectionFinished;
    public Rect? SelectedArea { get; private set; }

    public RegionSelectorWindow(Rect bounds, double dpiScale)
    {
        screenBounds = bounds;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Left = 0;
        Top = 0;
        Width = bounds.Width / dpiScale;
        Height = bounds.Height / dpiScale;
        Cursor = System.Windows.Input.Cursors.Cross;
        canvas.Background = Brushes.Transparent;
        Content = canvas;
        var instruction = new System.Windows.Controls.TextBlock
        {
            Text = "左键拖选整张棋盘（含最外圈棋子边缘） · 右键取消",
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromArgb(210, 8, 24, 39)),
            FontSize = 18,
            Padding = new Thickness(12),
            IsHitTestVisible = false
        };
        canvas.Children.Add(instruction);
        Canvas.SetLeft(instruction, 20);
        Canvas.SetTop(instruction, 20);
        canvas.MouseLeftButtonDown += StartSelection;
        canvas.MouseMove += UpdateSelection;
        canvas.MouseLeftButtonUp += FinishSelection;
        canvas.MouseRightButtonDown += (_, _) => Finish(null);
        Closed += (_, _) =>
        {
            try
            {
                if (windowSource is not null && windowHook is not null)
                    windowSource.RemoveHook(windowHook);
            }
            finally
            {
                windowSource = null;
                windowHook = null;
                SelectionFinished = null;
                System.Windows.Input.Mouse.Capture(null);
                canvas.Children.Clear();
            }
        };
        SourceInitialized += (_, _) =>
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var style = GetWindowLong(handle, -20);
            SetWindowLong(handle, -20, style | 0x08000000);
            if (!SetWindowPos(handle, new IntPtr(-1), (int)screenBounds.Left, (int)screenBounds.Top,
                    (int)screenBounds.Width, (int)screenBounds.Height, 0x0010 | 0x0040))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            windowSource = System.Windows.Interop.HwndSource.FromHwnd(handle);
            if (windowSource is not null)
            {
                windowHook = WindowMessageHook;
                windowSource.AddHook(windowHook);
            }
        };
        Loaded += (_, _) => Topmost = true;
    }

    private IntPtr WindowMessageHook(
        IntPtr hwnd,
        int message,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if (message == 0x0021)
        {
            handled = true;
            return new IntPtr(3);
        }
        return IntPtr.Zero;
    }

    private void StartSelection(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        start = e.GetPosition(canvas);
        end = start;
        selection = new WpfRectangle
        {
            Stroke = new SolidColorBrush(Color.FromRgb(56, 221, 243)),
            StrokeThickness = 2,
            Fill = new SolidColorBrush(Color.FromArgb(26, 56, 221, 243))
        };
        canvas.Children.Add(selection);
        Canvas.SetLeft(selection, start.X);
        Canvas.SetTop(selection, start.Y);
        canvas.CaptureMouse();
    }

    private void UpdateSelection(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (selection is null || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
        var point = e.GetPosition(canvas);
        end = point;
        Canvas.SetLeft(selection, Math.Min(start.X, point.X));
        Canvas.SetTop(selection, Math.Min(start.Y, point.Y));
        selection.Width = Math.Abs(point.X - start.X);
        selection.Height = Math.Abs(point.Y - start.Y);
    }

    private void FinishSelection(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (selection is null) return;
        end = e.GetPosition(canvas);
        UpdateSelection(sender, e);
        var startOnScreen = canvas.PointToScreen(start);
        var endOnScreen = canvas.PointToScreen(end);
        var selected = new Rect(
            Math.Min(startOnScreen.X, endOnScreen.X),
            Math.Min(startOnScreen.Y, endOnScreen.Y),
            Math.Abs(endOnScreen.X - startOnScreen.X),
            Math.Abs(endOnScreen.Y - startOnScreen.Y));
        if (selected.Width >= 180 && selected.Height >= 220)
        {
            SelectedArea = selected;
            Finish(SelectedArea);
        }
        else
            Finish(null);

        e.Handled = true;
    }

    private void Finish(Rect? area)
    {
        SelectedArea = area;
        try
        {
            SelectionFinished?.Invoke(area);
        }
        finally
        {
            System.Windows.Input.Mouse.Capture(null);
            Close();
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr handle, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr handle, int index, int value);
    [DllImport("user32.dll", EntryPoint = "SetWindowPos", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}

internal sealed class HintOverlay : Window
{
    private readonly Canvas canvas = new();
    private bool isTopmost = true;
    private ChessMove? displayedMove;
    private Rect? displayedGridArea;
    private bool displayedRotate;
    private double displayedDpiScale;
    private DoubleAnimation? displayedMovementAnimation;

    public HintOverlay()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        IsHitTestVisible = false;
        Content = canvas;
        SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var style = GetWindowLong(hwnd, -20);
            SetWindowLong(hwnd, -20, style | 0x20 | 0x80);
        };
    }

    public IntPtr Handle => new System.Windows.Interop.WindowInteropHelper(this).Handle;

    public void ShowMove(
        Rect gridArea,
        ChessMove move,
        bool rotate,
        double dpiScale)
    {
        if (IsVisible && displayedMove == move && displayedGridArea == gridArea &&
            displayedRotate == rotate && displayedDpiScale == dpiScale)
            return;

        var width = gridArea.Width / dpiScale;
        var height = gridArea.Height / dpiScale;
        Left = 0;
        Top = 0;
        Width = width;
        Height = height;
        canvas.Width = width;
        canvas.Height = height;
        canvas.Children.Clear();
        var from = ScreenPoint(move.From, width, height, rotate);
        var to = ScreenPoint(move.To, width, height, rotate);
        var line = new Line
        {
            X1 = from.X, Y1 = from.Y, X2 = to.X, Y2 = to.Y,
            Stroke = new SolidColorBrush(Color.FromArgb(190, 80, 220, 120)),
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeThickness = 7,
            Opacity = 1
        };
        canvas.Children.Add(line);
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var length = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
        var ux = dx / length;
        var uy = dy / length;
        var basePoint = new WpfPoint(to.X - ux * 26, to.Y - uy * 26);
        var wing = new WpfPoint(-uy * 12, ux * 12);
        var arrow = new Polygon
        {
            Points = new PointCollection
            {
                to,
                new WpfPoint(basePoint.X + wing.X, basePoint.Y + wing.Y),
                new WpfPoint(basePoint.X - wing.X, basePoint.Y - wing.Y)
            },
            Fill = Brushes.LimeGreen,
            Opacity = 1
        };
        canvas.Children.Add(arrow);
        foreach (var (point, color) in new[]
                 {
                     (from, Color.FromRgb(62, 190, 103)),
                     (to, Color.FromRgb(85, 255, 130))
                 })
        {
            var marker = new Ellipse
            {
                Width = 24, Height = 24, Fill = Brushes.Transparent,
                Stroke = new SolidColorBrush(color), StrokeThickness = 4,
                Opacity = 1
            };
            Canvas.SetLeft(marker, point.X - 12);
            Canvas.SetTop(marker, point.Y - 12);
            canvas.Children.Add(marker);
        }
        const double markerRadius = 9;
        var movingMarker = new Ellipse
        {
            Width = markerRadius * 2,
            Height = markerRadius * 2,
            Fill = Brushes.LimeGreen,
            Stroke = Brushes.White,
            StrokeThickness = 2,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(movingMarker, from.X - markerRadius);
        Canvas.SetTop(movingMarker, from.Y - markerRadius);
        var movementDuration = TimeSpan.FromMilliseconds(900);
        var movement = new DoubleAnimation(
            from.X - markerRadius, to.X - markerRadius, movementDuration)
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            RepeatBehavior = RepeatBehavior.Forever
        };
        displayedMovementAnimation = movement;
        movingMarker.BeginAnimation(Canvas.LeftProperty, movement);
        movingMarker.BeginAnimation(Canvas.TopProperty, new DoubleAnimation(
            from.Y - markerRadius, to.Y - markerRadius, movementDuration)
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            RepeatBehavior = RepeatBehavior.Forever
        });
        canvas.Children.Add(movingMarker);
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var insertAfter = isTopmost ? new IntPtr(-1) : IntPtr.Zero;
        if (!SetWindowPos(handle, insertAfter, (int)gridArea.Left, (int)gridArea.Top,
                (int)gridArea.Width, (int)gridArea.Height, 0x0010 | 0x0040))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        Opacity = 1;
        Topmost = isTopmost;
        displayedMove = move;
        displayedGridArea = gridArea;
        displayedRotate = rotate;
        displayedDpiScale = dpiScale;
    }

    public bool IsShowingMove => IsVisible && canvas.Children.Count > 0;
    internal bool HasContinuousMoveAnimation =>
        displayedMovementAnimation?.RepeatBehavior.Equals(RepeatBehavior.Forever) == true;

    public bool HideForCapture()
    {
        if (!IsShowingMove)
            return false;

        Hide();
        return true;
    }

    public void SetTopmost(bool value)
    {
        isTopmost = value;
        Topmost = value;
    }

    public void Clear()
    {
        canvas.Children.Clear();
        displayedMove = null;
        displayedGridArea = null;
        displayedMovementAnimation = null;
        Hide();
    }

    private static WpfPoint ScreenPoint(int square, double width, double height, bool rotate)
    {
        var row = square / 9;
        var col = square % 9;
        if (rotate) { row = 9 - row; col = 8 - col; }
        return new WpfPoint(
            width * col / 8,
            height * row / 9);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr handle, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr handle, int index, int value);
    [DllImport("user32.dll", EntryPoint = "SetWindowPos", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
