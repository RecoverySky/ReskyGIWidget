using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ReskyGIWidget.Services;
using ReskyGIWidget.ViewModels;

namespace ReskyGIWidget.Views;

public partial class MainWindow : Window
{
    private readonly WidgetViewModel _vm = new();
    private readonly DispatcherTimer _tickTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTimeOffset _lastAttempt = DateTimeOffset.MinValue;
    private SettingsWindow? _settingsWindow;
    private IntPtr _hwnd;
    private bool _dragging;
    private NativeDesktop.POINT _dragStartCursor;
    private NativeDesktop.RECT _dragStartRect;
    private bool _refreshing;
    private bool _attachedLayer;
    private string? _captchaError;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        _tickTimer.Tick += (_, _) => OnTick();
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        };
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        RestoreWindowPosition();
        ApplySettings();
        _tickTimer.Start();
        AttachToDesktopLayer();

        if (App.Settings.HasCookie && App.Settings.HasRole)
        {
            _vm.SetStatus("正在查询…");
            await RefreshAsync(manual: false);
        }
        else
        {
            _vm.SetEmpty();
            _vm.SetStatus("未登录，点击右上角设置扫码登录");
        }
    }

    public void AttachToDesktopLayer()
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == IntPtr.Zero) return;
        // 贴桌面层模式不把窗口 SetParent 到 SHELLDLL_DefView（WPF 窗口作为
        // 跨进程子窗口不会渲染），而是保持顶层逐像素透明窗口，并把窗口放到
        // 顶层 Z 序的最底部：普通窗口都在它上面，桌面图标由 Progman 的透明
        // 分层窗口绘制，因此显示效果就是“图标之下、普通窗口之下”。
        _attachedLayer = App.Settings.DesktopLayer;
        if (_attachedLayer)
        {
            var owner = NativeDesktop.GetDesktopOwner();
            if (owner != IntPtr.Zero)
                new WindowInteropHelper(this).Owner = owner;
            NativeDesktop.KeepAtBottom(_hwnd);
        }
        RestoreWindowPosition();
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        _tickTimer.Stop();
        SaveWindowPosition();
    }

    private void RestoreWindowPosition()
    {
        if (_hwnd == IntPtr.Zero) return;
        double vx = SystemParameters.VirtualScreenLeft;
        double vy = SystemParameters.VirtualScreenTop;
        double vw = SystemParameters.VirtualScreenWidth;
        double vh = SystemParameters.VirtualScreenHeight;
        double x, y;
        bool useSaved = App.Settings.WindowX != int.MinValue &&
                        App.Settings.WindowY != int.MinValue;
        if (useSaved)
        {
            x = App.Settings.WindowX;
            y = App.Settings.WindowY;
            if (x < vx - 40 || x > vx + vw - 80 || y < vy - 10 || y > vy + vh - 60)
            {
                useSaved = false;
            }
        }
        else
        {
            x = 0;
            y = 0;
        }
        if (!useSaved)
        {
            var wa = SystemParameters.WorkArea;
            double width = double.IsNaN(Width) ? 380 : Width;
            x = wa.Right - width - 24;
            y = wa.Top + 24;
            if (x < vx) x = vx;
            if (y < vy) y = vy;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        NativeDesktop.MoveToScreen(
            _hwnd,
            (int)Math.Round(x * dpi.DpiScaleX),
            (int)Math.Round(y * dpi.DpiScaleY));
    }

    private void SaveWindowPosition()
    {
        if (_hwnd == IntPtr.Zero) return;
        if (!NativeDesktop.GetWindowRect(_hwnd, out var rect)) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        App.Settings.WindowX = (int)Math.Round(rect.Left / dpi.DpiScaleX);
        App.Settings.WindowY = (int)Math.Round(rect.Top / dpi.DpiScaleY);
        App.SaveSettings();
    }

    private void ApplySettings()
    {
        var hidden = App.Settings.HiddenComponents;
        ResinCard.Visibility = hidden.Contains("resin") ? Visibility.Collapsed : Visibility.Visible;
        CommissionsCard.Visibility = hidden.Contains("commissions") ? Visibility.Collapsed : Visibility.Visible;
        WeeklyCard.Visibility = hidden.Contains("weekly") ? Visibility.Collapsed : Visibility.Visible;
        ExpeditionsCard.Visibility = hidden.Contains("expeditions") ? Visibility.Collapsed : Visibility.Visible;
        HomeCard.Visibility = hidden.Contains("home") ? Visibility.Collapsed : Visibility.Visible;
        TransformerCard.Visibility = hidden.Contains("transformer") ? Visibility.Collapsed : Visibility.Visible;

        var account = App.Settings.HasCookie && App.Settings.HasRole
            ? $"{App.Settings.Nickname} · UID {App.Settings.Uid}"
            : "未登录";
        _vm.SetAccount(account);
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        _ = RefreshAsync(manual: true);
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        OpenSettings();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OpenSettings()
    {
        if (_settingsWindow is { IsLoaded: true })
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow();
        _settingsWindow.SettingsChanged += ApplySettings;
        _settingsWindow.AccountChanged += OnAccountChanged;
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.WindowStartupLocation = WindowStartupLocation.Manual;
        _settingsWindow.Left = 0;
        _settingsWindow.Top = 0;
        _settingsWindow.Show();
        PositionSettingsWindow(_settingsWindow);
        _settingsWindow.ContentRendered += (_, _) => PositionSettingsWindow(_settingsWindow);
    }

    private void PositionSettingsWindow(Window window)
    {
        var settingsHwnd = new WindowInteropHelper(window).Handle;
        if (_hwnd != IntPtr.Zero && settingsHwnd != IntPtr.Zero &&
            NativeDesktop.GetWindowRect(_hwnd, out var mainRect) &&
            NativeDesktop.GetWindowRect(settingsHwnd, out var settingsRect))
        {
            int settingsWidth = settingsRect.Right - settingsRect.Left;
            int settingsHeight = settingsRect.Bottom - settingsRect.Top;
            int mainWidth = mainRect.Right - mainRect.Left;
            int x = mainRect.Left + (mainWidth - settingsWidth) / 2;
            int y = mainRect.Top;
            var work = NativeDesktop.GetMonitorWorkArea(_hwnd);
            if (work.Right > work.Left && work.Bottom > work.Top)
            {
                if (x < work.Left) x = work.Left;
                if (x + settingsWidth > work.Right) x = work.Right - settingsWidth;
                if (y < work.Top) y = work.Top;
                if (y + settingsHeight > work.Bottom) y = work.Bottom - settingsHeight;
            }
            NativeDesktop.SetWindowPosition(settingsHwnd, x, y);
        }
    }

    private async void OnAccountChanged()
    {
        ApplySettings();
        if (App.Settings.HasCookie && App.Settings.HasRole)
        {
            await RefreshAsync(manual: false);
        }
        else
        {
            _vm.SetEmpty();
            _vm.SetStatus("未登录，点击右上角设置扫码登录");
        }
    }

    private void OnTick()
    {
        var now = DateTimeOffset.UtcNow;
        if (_attachedLayer && _hwnd != IntPtr.Zero)
            NativeDesktop.KeepAtBottom(_hwnd);
        _vm.UpdateCountdowns(now);
        bool transformerDue = _vm.ConsumeTransformerRefreshRequest();
        if (transformerDue && !_refreshing && App.Settings.HasCookie && App.Settings.HasRole)
        {
            _ = RefreshAsync(manual: false);
        }
        if (_refreshing) return;
        if (!App.Settings.HasCookie || !App.Settings.HasRole) return;
        if (App.Settings.RefreshMinutes <= 0) return;
        var interval = TimeSpan.FromMinutes(App.Settings.RefreshMinutes);
        if (now - _lastAttempt >= interval)
        {
            _ = RefreshAsync(manual: false);
        }
    }

    private async Task RefreshAsync(bool manual)
    {
        if (_refreshing) return;
        if (!App.Settings.HasCookie || !App.Settings.HasRole)
        {
            _vm.SetStatus("未登录，请在设置中扫码登录");
            return;
        }

        _refreshing = true;
        _lastAttempt = DateTimeOffset.UtcNow;
        try
        {
            if (manual) _vm.SetStatus("正在刷新…");
            await App.Fingerprint.EnsureInitializedAsync();
            var cookie = SettingsStore.UnprotectCookie(App.Settings.CookieProtected);
            if (string.IsNullOrEmpty(cookie))
            {
                _vm.SetStatus("Cookie 已失效，请在设置中重新扫码登录");
                return;
            }

            var response = await App.Api.GetDailyNoteAsync(
                cookie,
                App.Settings.Uid,
                App.Settings.Server,
                App.Fingerprint);

            if (response.NeedsVerification)
            {
                _vm.SetStatus("需要安全验证，请在弹出的窗口完成验证…");
                var extraHeaders = await RunCaptchaAsync(cookie);
                if (extraHeaders is null)
                {
                    _vm.SetStatus(_captchaError ?? "安全验证未完成或已取消");
                    return;
                }
                response = await App.Api.GetDailyNoteAsync(
                    cookie,
                    App.Settings.Uid,
                    App.Settings.Server,
                    App.Fingerprint,
                    extraHeaders);
            }

            if (response.IsOk && response.Data is not null)
            {
                _vm.SetData(response.Data);
                _vm.SetStatus("上次刷新：" + DateTime.Now.ToString("HH:mm:ss"));
            }
            else if (response.Retcode is 10001 or -100 or -101)
            {
                _vm.SetStatus("登录已失效，请在设置中重新扫码登录");
            }
            else if (response.NeedsVerification)
            {
                _vm.SetStatus("安全验证未通过，请重试刷新");
            }
            else
            {
                _vm.SetStatus("刷新失败：" + (string.IsNullOrWhiteSpace(response.Message)
                    ? $"错误码 {response.Retcode}"
                    : response.Message));
            }
        }
        catch (Exception ex)
        {
            _vm.SetStatus("刷新失败：" + ex.Message);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private async Task<Dictionary<string, string>?> RunCaptchaAsync(string cookie)
    {
        _captchaError = null;
        VerificationChallenge challenge;
        try
        {
            var response = await App.Api.CreateVerificationAsync(cookie, App.Fingerprint);
            if (!response.IsOk || response.Data is null)
            {
                _captchaError = "获取验证码失败：" + (string.IsNullOrWhiteSpace(response.Message)
                    ? $"错误码 {response.Retcode}"
                    : response.Message);
                _vm.SetStatus(_captchaError);
                return null;
            }
            challenge = response.Data;
        }
        catch (Exception ex)
        {
            _captchaError = "获取验证码失败：" + ex.Message;
            _vm.SetStatus(_captchaError);
            return null;
        }

        bool hasChallenge = challenge.IsV4
            ? !string.IsNullOrEmpty(challenge.CaptchaId)
            : !string.IsNullOrEmpty(challenge.Gt) && !string.IsNullOrEmpty(challenge.Challenge);
        if (!hasChallenge)
        {
            _captchaError = "获取验证码失败：接口未返回验证码参数";
            _vm.SetStatus(_captchaError);
            return null;
        }

        var captchaWindow = new CaptchaWindow(challenge);
        captchaWindow.Show();
        var result = await captchaWindow.WaitForResultAsync();
        if (result is null)
        {
            _captchaError = "安全验证未完成或已取消";
            return null;
        }

        string serverChallenge;
        try
        {
            var verify = await App.Api.VerifyVerificationAsync(
                cookie,
                App.Fingerprint,
                result);
            if (!verify.IsOk || verify.Data is null || string.IsNullOrEmpty(verify.Data.Challenge))
            {
                _captchaError = "验证码校验失败：" + (string.IsNullOrWhiteSpace(verify.Message)
                    ? $"错误码 {verify.Retcode}"
                    : verify.Message);
                _vm.SetStatus(_captchaError);
                return null;
            }
            serverChallenge = verify.Data.Challenge;
        }
        catch (Exception ex)
        {
            _captchaError = "提交验证码失败：" + ex.Message;
            _vm.SetStatus(_captchaError);
            return null;
        }

        return new Dictionary<string, string>
        {
            ["x-rpc-challenge"] = serverChallenge,
        };
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_NCHITTEST = 0x0084;
        const int WM_MOUSEACTIVATE = 0x0021;
        const int WM_WINDOWPOSCHANGING = 0x0046;
        const int HTTRANSPARENT = -1;
        const int HTCLIENT = 1;
        const int MA_NOACTIVATE = 3;
        const uint SWP_NOZORDER = 0x0004;
        if (msg == WM_MOUSEACTIVATE && _attachedLayer)
        {
            handled = true;
            return new IntPtr(MA_NOACTIVATE);
        }
        if (msg == WM_WINDOWPOSCHANGING && _attachedLayer && lParam != IntPtr.Zero)
        {
            var pos = System.Runtime.InteropServices.Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if ((pos.flags & SWP_NOZORDER) == 0)
            {
                pos.hwndInsertAfter = new IntPtr(1); // HWND_BOTTOM
                System.Runtime.InteropServices.Marshal.StructureToPtr(pos, lParam, false);
            }
        }
        if (msg == WM_NCHITTEST && _hwnd != IntPtr.Zero)
        {
            // 非交互区域返回 HTTRANSPARENT，让点击穿透到下面的桌面图标。
            long lp = lParam.ToInt64();
            int sx = (short)(lp & 0xFFFF);
            int sy = (short)((lp >> 16) & 0xFFFF);
            bool interactive = _dragging || IsScreenPointInteractive(sx, sy);
            handled = true;
            return new IntPtr(interactive ? HTCLIENT : HTTRANSPARENT);
        }
        return IntPtr.Zero;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    private bool IsScreenPointInteractive(int screenX, int screenY)
    {
        if (!NativeDesktop.GetWindowRect(_hwnd, out var rect)) return false;
        var dpi = VisualTreeHelper.GetDpi(this);
        double localX = (screenX - rect.Left) / dpi.DpiScaleX;
        double localY = (screenY - rect.Top) / dpi.DpiScaleY;
        if (localX < 0 || localY < 0 || localX > Root.ActualWidth || localY > Root.ActualHeight)
            return false;
        var hit = Root.InputHitTest(new Point(localX, localY)) as DependencyObject;
        return IsInteractive(hit);
    }

    private bool IsInteractive(DependencyObject? element)
    {
        var current = element;
        while (current is not null)
        {
            if (ReferenceEquals(current, TitleBar) || current is ButtonBase) return true;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<ButtonBase>(e.OriginalSource as DependencyObject) is not null) return;
        _dragging = true;
        NativeDesktop.GetCursorPos(out _dragStartCursor);
        NativeDesktop.GetWindowRect(_hwnd, out _dragStartRect);
        TitleBar.CaptureMouse();
        e.Handled = true;
    }

    private void TitleBar_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndDrag();
            return;
        }
        if (NativeDesktop.GetCursorPos(out var cursor))
        {
            int dx = cursor.X - _dragStartCursor.X;
            int dy = cursor.Y - _dragStartCursor.Y;
            NativeDesktop.MoveToScreen(_hwnd, _dragStartRect.Left + dx, _dragStartRect.Top + dy);
        }
    }

    private void TitleBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragging) EndDrag();
    }

    private void EndDrag()
    {
        _dragging = false;
        TitleBar.ReleaseMouseCapture();
    }

    private static T? FindAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        var current = element;
        while (current is not null)
        {
            if (current is T typed) return typed;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }
}
