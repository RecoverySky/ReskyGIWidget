using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using QRCoder;
using ReskyGIWidget.Models;
using ReskyGIWidget.Services;

namespace ReskyGIWidget.Views;

public partial class SettingsWindow : Window
{
    private bool _loading = true;
    private CancellationTokenSource? _qrCts;
    private QrExchangeResult? _pendingExchange;
    private List<GameRole> _pendingRoles = new();

    public event Action? SettingsChanged;
    public event Action? AccountChanged;

    public SettingsWindow()
    {
        InitializeComponent();
        MaxHeight = Math.Max(360, SystemParameters.WorkArea.Height - 32);
        BuildRefreshOptions();
        BuildComponentChecks();
        StartupCheck.IsChecked = App.Settings.StartWithWindows;
        DesktopLayerCheck.IsChecked = App.Settings.DesktopLayer;
        UpdateLoginUi();
        _loading = false;

        Loaded += async (_, _) =>
        {
            if (!(App.Settings.HasCookie && App.Settings.HasRole))
            {
                await StartQrAsync();
            }
        };
        Closing += (_, _) =>
        {
            _qrCts?.Cancel();
            _qrCts?.Dispose();
            _qrCts = null;
        };
    }

    private void BuildRefreshOptions()
    {
        var options = new (string Label, int Value)[]
        {
            ("5 分钟", 5),
            ("30 分钟", 30),
            ("1 小时", 60),
            ("1 天", 1440),
            ("不自动刷新", 0),
        };

        int selectedIndex = 0;
        for (int i = 0; i < options.Length; i++)
        {
            var (label, value) = options[i];
            RefreshCombo.Items.Add(new ComboBoxItem { Content = label, Tag = value });
            if (value == App.Settings.RefreshMinutes) selectedIndex = i;
        }
        RefreshCombo.SelectedIndex = selectedIndex;
    }

    private void BuildComponentChecks()
    {
        var hidden = new HashSet<string>(App.Settings.HiddenComponents, StringComparer.Ordinal);
        foreach (var component in WidgetComponents.All)
        {
            var check = new CheckBox
            {
                Content = component.Title,
                Tag = component.Key,
                Margin = new Thickness(0, 5, 0, 5),
                IsChecked = !hidden.Contains(component.Key),
            };
            check.Checked += Component_Changed;
            check.Unchecked += Component_Changed;
            ComponentsPanel.Children.Add(check);
        }
    }

    private void UpdateLoginUi()
    {
        bool loggedIn = App.Settings.HasCookie && App.Settings.HasRole;
        LoggedInPanel.Visibility = loggedIn ? Visibility.Visible : Visibility.Collapsed;
        LoggedOutPanel.Visibility = loggedIn ? Visibility.Collapsed : Visibility.Visible;
        if (loggedIn)
        {
            var server = App.Settings.Server switch
            {
                "cn_gf01" => "天空岛",
                "cn_qd01" => "世界树",
                var other => string.IsNullOrEmpty(other) ? "" : other,
            };
            var serverText = string.IsNullOrEmpty(server) ? "" : " · " + server;
            AccountInfo.Text = $"{App.Settings.Nickname}\nUID {App.Settings.Uid}{serverText} · {App.Settings.Level} 级";
        }
        else
        {
            AccountInfo.Text = "";
        }
    }

    private async Task StartQrAsync()
    {
        _qrCts?.Cancel();
        _qrCts?.Dispose();
        _qrCts = new CancellationTokenSource();
        var ct = _qrCts.Token;

        _pendingExchange = null;
        _pendingRoles.Clear();
        RolePanel.Visibility = Visibility.Collapsed;
        QrImage.Source = null;
        QrStatus.Text = "正在获取二维码…";
        FooterStatus.Text = "";
        RefreshQrButton.IsEnabled = false;

        try
        {
            await App.Fingerprint.EnsureInitializedAsync();
            var session = await App.QrLogin.CreateQrAsync(App.Fingerprint, ct);
            if (ct.IsCancellationRequested) return;

            QrImage.Source = RenderQr(session.Url);
            if (QrImage.Source is null)
            {
                QrStatus.Text = "二维码生成失败，请刷新重试";
            }
            else
            {
                QrStatus.Text = "请使用米游社 App 扫码登录";
                _ = PollLoopAsync(session.Ticket, ct);
            }
            RefreshQrButton.IsEnabled = true;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            QrStatus.Text = "获取二维码失败：" + ex.Message;
            RefreshQrButton.IsEnabled = true;
        }
    }

    private async Task PollLoopAsync(string ticket, CancellationToken ct)
    {
        try
        {
            var deadline = DateTimeOffset.UtcNow.AddMinutes(5);
            while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(2000, ct);
                var poll = await App.QrLogin.QueryStatusAsync(ticket, App.Fingerprint, ct);
                if (ct.IsCancellationRequested) return;

                switch (poll.State)
                {
                    case QrState.Waiting:
                        continue;
                    case QrState.Scanned:
                        QrStatus.Text = "已扫码，请在手机上确认登录";
                        continue;
                    case QrState.Expired:
                        QrStatus.Text = "二维码已过期，请点击刷新";
                        return;
                    case QrState.Error:
                        QrStatus.Text = "查询登录状态失败：" + poll.Message;
                        return;
                    case QrState.Confirmed:
                        await CompleteLoginAsync(poll, ct);
                        return;
                }
            }
            if (!ct.IsCancellationRequested)
            {
                QrStatus.Text = "二维码已过期，请点击刷新";
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            QrStatus.Text = "查询登录状态失败：" + ex.Message;
        }
    }

    private async Task CompleteLoginAsync(QrPollResult poll, CancellationToken ct)
    {
        QrStatus.Text = "已确认，正在获取角色…";
        try
        {
            var exchange = await App.QrLogin.ExchangeAsync(poll, App.Fingerprint, ct);
            var roles = await App.Api.DetectRolesAsync(exchange.Cookie, App.Fingerprint, ct);
            if (ct.IsCancellationRequested) return;

            if (roles.Count == 0)
            {
                var detail = string.IsNullOrEmpty(App.Api.LastRoleError)
                    ? ""
                    : "\n" + App.Api.LastRoleError;
                QrStatus.Text = "登录成功，但未找到国服原神角色（本工具仅支持国服）" + detail;
                return;
            }
            if (roles.Count == 1)
            {
                ApplyRole(exchange, roles[0]);
                return;
            }

            _pendingExchange = exchange;
            _pendingRoles = roles;
            RoleCombo.ItemsSource = roles.Select(r => $"{r.Nickname}（UID {r.Uid}）").ToList();
            RoleCombo.SelectedIndex = 0;
            RolePanel.Visibility = Visibility.Visible;
            QrStatus.Text = "发现多个角色，请选择要显示的角色";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            QrStatus.Text = "登录失败：" + ex.Message;
        }
    }

    private void ApplyRole(QrExchangeResult exchange, GameRole role)
    {
        App.Settings.CookieProtected = SettingsStore.ProtectCookie(exchange.Cookie);
        App.Settings.Uid = role.Uid;
        App.Settings.Server = role.Region;
        App.Settings.Nickname = role.Nickname;
        App.Settings.Level = role.Level;
        App.SaveSettings();

        _qrCts?.Cancel();
        _pendingExchange = null;
        _pendingRoles.Clear();
        UpdateLoginUi();
        FooterStatus.Text = "登录成功";
        SettingsChanged?.Invoke();
        AccountChanged?.Invoke();
    }

    private void RefreshQrButton_Click(object sender, RoutedEventArgs e)
    {
        _ = StartQrAsync();
    }

    private void UseRoleButton_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingExchange is null) return;
        int index = RoleCombo.SelectedIndex;
        if (index < 0 || index >= _pendingRoles.Count) return;
        ApplyRole(_pendingExchange, _pendingRoles[index]);
    }

    private void CopyCookieButton_Click(object sender, RoutedEventArgs e)
    {
        var cookie = SettingsStore.UnprotectCookie(App.Settings.CookieProtected);
        if (string.IsNullOrEmpty(cookie))
        {
            FooterStatus.Text = "Cookie 解密失败，请重新扫码登录";
            return;
        }
        try
        {
            Clipboard.SetText(cookie);
            FooterStatus.Text = "Cookie 已复制到剪贴板";
        }
        catch (Exception ex)
        {
            FooterStatus.Text = "复制失败：" + ex.Message;
        }
    }

    private async void LogoutButton_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.CookieProtected = "";
        App.Settings.Uid = "";
        App.Settings.Server = "";
        App.Settings.Nickname = "";
        App.Settings.Level = 0;
        App.SaveSettings();
        UpdateLoginUi();
        FooterStatus.Text = "已注销";
        SettingsChanged?.Invoke();
        AccountChanged?.Invoke();
        await StartQrAsync();
    }

    private void RefreshCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (RefreshCombo.SelectedItem is ComboBoxItem { Tag: int minutes })
        {
            App.Settings.RefreshMinutes = minutes;
            App.SaveSettings();
            SettingsChanged?.Invoke();
        }
    }

    private async void StartupCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Settings.StartWithWindows = StartupCheck.IsChecked == true;
        await StartupManager.ApplyAsync(App.Settings.StartWithWindows);
        App.SaveSettings();
    }

    private void DesktopLayerCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Settings.DesktopLayer = DesktopLayerCheck.IsChecked == true;
        App.SaveSettings();
        FooterStatus.Text = "桌面层设置将在下次启动时生效";
    }

    private void Component_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var hidden = new List<string>();
        foreach (var check in ComponentsPanel.Children.OfType<CheckBox>())
        {
            if (check.Tag is string key && check.IsChecked != true)
            {
                hidden.Add(key);
            }
        }
        App.Settings.HiddenComponents = hidden;
        App.SaveSettings();
        SettingsChanged?.Invoke();
    }

    private void HeaderBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch { }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private static BitmapImage? RenderQr(string text)
    {
        try
        {
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
            var png = new PngByteQRCode(data);
            byte[] bytes = png.GetGraphic(8);
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }
}
