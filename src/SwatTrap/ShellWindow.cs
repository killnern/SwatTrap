using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using SwatTrap.Core;

namespace SwatTrap;

/// <summary>
/// Окно без рамки с WebView2: весь интерфейс — веб-страница из папки ui рядом с exe.
/// Страница общается с логикой через <see cref="UiApi"/> (JSON-сообщения postMessage).
/// </summary>
public sealed class ShellWindow : Window
{
    private const string Host = "swattrap.local";

    private readonly WebView2 _web = new();
    private readonly Grid _root = new();
    private readonly UiApi _api;
    private bool _allowClose;
    private DispatcherTimer? _closeFallback;

    /// <param name="launchUri">Если задано — компактное окно запуска игры с сайта.</param>
    public ShellWindow(string? launchUri = null)
    {
        bool launchMode = launchUri != null;
        Title = "SwatTrap";
        Width = launchMode ? 560 : 1280;
        Height = launchMode ? 360 : 780;
        MinWidth = launchMode ? 480 : 380;
        MinHeight = launchMode ? 300 : 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        ResizeMode = launchMode ? ResizeMode.CanMinimize : ResizeMode.CanResize;
        Background = Brushes.Black;
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/logo.png"));

        // Рамку и заголовок рисует страница; WindowChrome оставляет системные анимации и привязку к краям.
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(0),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });

        _web.DefaultBackgroundColor = System.Drawing.Color.Black;
        _root.Children.Add(_web);
        Content = _root;

        _api = new UiApi(this, launchUri);

        SourceInitialized += (_, _) =>
        {
            ApplyDwmStyle();
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WndProc);
        };
        StateChanged += (_, _) => Post("window", new { maximized = WindowState == WindowState.Maximized });
        Loaded += async (_, _) => await InitWebAsync(launchMode);
        Closing += OnClosing;
        Closed += (_, _) => App.Current.TryShutdown();
    }

    private async Task InitWebAsync(bool launchMode)
    {
        try
        {
            var options = new CoreWebView2EnvironmentOptions(
                "--autoplay-policy=no-user-gesture-required --disable-features=msSmartScreenProtection");
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Paths.Base, "WebView2"), options);
            await _web.EnsureCoreWebView2Async(env);
        }
        catch (Exception ex)
        {
            Log.Write($"WebView2 не запустился: {ex}");
            MessageBox.Show(this,
                "Не удалось запустить WebView2 Runtime. Установи его с сайта Microsoft (Evergreen Runtime) и запусти SwatTrap снова.\n\n" + ex.Message,
                "SwatTrap", MessageBoxButton.OK, MessageBoxImage.Error);
            _allowClose = true;
            Close();
            return;
        }

        var core = _web.CoreWebView2;
        var uiDir = Path.Combine(AppContext.BaseDirectory, "ui");
        core.SetVirtualHostNameToFolderMapping(Host, uiDir, CoreWebView2HostResourceAccessKind.Allow);

        var s = core.Settings;
        s.AreDefaultContextMenusEnabled = false;
        s.AreDevToolsEnabled = Environment.GetCommandLineArgs().Contains("--devtools");
        s.IsStatusBarEnabled = false;
        s.IsZoomControlEnabled = false;
        s.AreBrowserAcceleratorKeysEnabled = false;
        s.IsPasswordAutosaveEnabled = false;
        s.IsGeneralAutofillEnabled = false;

        core.WebMessageReceived += (_, e) => _api.Handle(e.WebMessageAsJson);
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.NavigationStarting += (_, e) =>
        {
            // Никуда, кроме своей страницы.
            if (!e.Uri.StartsWith($"https://{Host}/", StringComparison.OrdinalIgnoreCase))
                e.Cancel = true;
        };

        var args = Environment.GetCommandLineArgs();
        var query = launchMode ? "?mode=launch" : "";
        if (args.Contains("--bench"))
        {
            query = "?bench=exit";
            if (args.Contains("--bench-max"))
                WindowState = WindowState.Maximized;
        }
        // --intro chrome|horror — показать интро в этом стиле (только на этот запуск)
        var introIndex = Array.IndexOf(args, "--intro");
        if (introIndex >= 0 && introIndex + 1 < args.Length && args[introIndex + 1] is "chrome" or "horror")
            query += (query.Length == 0 ? "?" : "&") + "introStyle=" + args[introIndex + 1];
        core.Navigate($"https://{Host}/index.html{query}");
    }

    /// <summary>Событие для страницы: { ev, d }.</summary>
    public void Post(string ev, object? data)
    {
        if (_web.CoreWebView2 == null) return;
        var json = JsonSerializer.Serialize(new { ev, d = data }, UiApi.Json);
        _web.CoreWebView2.PostWebMessageAsJson(json);
    }

    public void PostRaw(string json) => _web.CoreWebView2?.PostWebMessageAsJson(json);

    // ───────────── Окно ─────────────

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose || _web.CoreWebView2 == null)
            return;
        // Alt+F4 или закрытие с панели задач: пусть страница сыграет обратное интро, потом закроет сама.
        e.Cancel = true;
        Post("exitRequest", null);
        _closeFallback ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _closeFallback.Tick += (_, _) => { _closeFallback.Stop(); ForceClose(); };
        _closeFallback.Start();
    }

    public void ForceClose()
    {
        _allowClose = true;
        _closeFallback?.Stop();
        Close();
    }

    /// <summary>Режим игры: окно уходит в трей, страница засыпает и не тратит ресурсы.</summary>
    public async void HideToTray()
    {
        Hide();
        if (_web.CoreWebView2 is { } core)
        {
            try { await core.TrySuspendAsync(); }
            catch (Exception ex) { Log.Write($"WebView2 не уснул: {ex.Message}"); }
        }
        App.Current.Tray?.Notify("SwatTrap в трее", "Хорошей игры. Клик по значку — открыть SwatTrap.");
    }

    public void RestoreFromTray()
    {
        if (_web.CoreWebView2 is { IsSuspended: true } core)
            core.Resume();
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Post("shown", null);
    }

    public void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private const int WM_NCLBUTTONDOWN = 0xA1;

    /// <summary>Начать перетаскивание (HTCAPTION = 2) или растягивание за край (HTLEFT…HTBOTTOMRIGHT = 10…17).</summary>
    public void BeginNonClientDrag(int hitTest)
    {
        if (hitTest != 2 && ResizeMode != ResizeMode.CanResize)
            return;
        if (hitTest != 2 && WindowState == WindowState.Maximized)
            return;
        var hwnd = new WindowInteropHelper(this).Handle;
        ReleaseCapture();
        SendMessage(hwnd, WM_NCLBUTTONDOWN, (IntPtr)hitTest, IntPtr.Zero);
    }

    private void ApplyDwmStyle()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int dark = 1;
        DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));          // DWMWA_USE_IMMERSIVE_DARK_MODE
        int round = 2;
        DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));         // DWMWA_WINDOW_CORNER_PREFERENCE = ROUND
        int border = 0x00101010;
        DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int));        // DWMWA_BORDER_COLOR
    }

    // Развёрнутое окно без рамки по умолчанию закрывает панель задач — ограничиваем рабочей областью монитора.
    private const int WM_GETMINMAXINFO = 0x0024;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_GETMINMAXINFO)
        {
            var monitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
            {
                var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                mmi.ptMaxPosition.X = info.rcWork.Left - info.rcMonitor.Left;
                mmi.ptMaxPosition.Y = info.rcWork.Top - info.rcMonitor.Top;
                mmi.ptMaxSize.X = info.rcWork.Right - info.rcWork.Left;
                mmi.ptMaxSize.Y = info.rcWork.Bottom - info.rcWork.Top;
                Marshal.StructureToPtr(mmi, lParam, true);
            }
        }
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
