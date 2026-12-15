using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using ReskyGIWidget.Models;
using ReskyGIWidget.Services;

namespace ReskyGIWidget.Views;

public partial class CaptchaWindow : Window
{
    private readonly TaskCompletionSource<CaptchaResult?> _tcs = new();
    private readonly VerificationChallenge _challenge;
    private bool _completed;

    public CaptchaWindow(VerificationChallenge challenge)
    {
        InitializeComponent();
        _challenge = challenge;
        Loaded += CaptchaWindow_Loaded;
        Closing += CaptchaWindow_Closing;
    }

    public Task<CaptchaResult?> WaitForResultAsync() => _tcs.Task;

    private async void CaptchaWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var area = SystemParameters.WorkArea;
        Width = Math.Max(340, Math.Min(480, area.Width - 32));
        Height = Math.Max(480, Math.Min(740, area.Height - 32));
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + (area.Height - Height) / 2;

        try
        {
            var dataDir = AppPaths.WebView2Directory;
            Directory.CreateDirectory(dataDir);
            var env = await CoreWebView2Environment.CreateAsync(null, dataDir);
            await WebView.EnsureCoreWebView2Async(env);
            WebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            WebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
            WebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            WebView.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = false;
            WebView.CoreWebView2.ProcessFailed += CoreWebView2_ProcessFailed;
            WebView.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;

            // Serve the captcha page from a real https origin instead of NavigateToString.
            // An about:blank/opaque origin makes Geetest's script throw SecurityError
            // (localStorage is unavailable), which left the verification window blank.
            var htmlDir = AppPaths.CaptchaDirectory;
            Directory.CreateDirectory(htmlDir);
            File.WriteAllText(
                Path.Combine(htmlDir, "index.html"),
                BuildHtml(_challenge),
                new UTF8Encoding(false));
            WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                "captcha.reskygi.local",
                htmlDir,
                CoreWebView2HostResourceAccessKind.Allow);
            WebView.CoreWebView2.Navigate("https://captcha.reskygi.local/index.html");
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            MessageBox.Show("验证页面初始化失败：" + ex.Message, "原神便笺", MessageBoxButton.OK, MessageBoxImage.Warning);
            Complete(null);
            Close();
        }
    }

    private void CoreWebView2_ProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (_completed) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_completed) return;
            MessageBox.Show("验证页面进程异常退出，请重试。", "原神便笺", MessageBoxButton.OK, MessageBoxImage.Warning);
            Complete(null);
            Close();
        });
    }

    private void CoreWebView2_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            string? payload = null;
            try { payload = e.TryGetWebMessageAsString(); } catch { }
            if (string.IsNullOrEmpty(payload)) payload = e.WebMessageAsJson;
            if (string.IsNullOrEmpty(payload)) return;

            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;

            var type = root.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String
                ? t.GetString()
                : "";
            if (type == "cancel")
            {
                Complete(null);
                Close();
                return;
            }
            if (type == "captcha")
            {
                var lotNumber = ReadString(root, "lot_number");
                if (!string.IsNullOrEmpty(lotNumber))
                {
                    var captchaOutput = ReadString(root, "captcha_output");
                    var passToken = ReadString(root, "pass_token");
                    var genTime = ReadString(root, "gen_time");
                    if (!string.IsNullOrEmpty(captchaOutput) &&
                        !string.IsNullOrEmpty(passToken) &&
                        !string.IsNullOrEmpty(genTime))
                    {
                        Complete(new CaptchaResult
                        {
                            IsV4 = true,
                            LotNumber = lotNumber,
                            CaptchaOutput = captchaOutput,
                            PassToken = passToken,
                            GenTime = genTime,
                        });
                        Close();
                    }
                    return;
                }

                var geetestChallenge = ReadString(root, "geetest_challenge");
                var geetestValidate = ReadString(root, "geetest_validate");
                var geetestSeccode = ReadString(root, "geetest_seccode");
                if (!string.IsNullOrEmpty(geetestChallenge) &&
                    !string.IsNullOrEmpty(geetestValidate) &&
                    !string.IsNullOrEmpty(geetestSeccode))
                {
                    Complete(new CaptchaResult
                    {
                        IsV4 = false,
                        Challenge = geetestChallenge,
                        Validate = geetestValidate,
                        Seccode = geetestSeccode,
                    });
                    Close();
                }
            }
            else if (type == "error")
            {
                var message = ReadString(root, "message");
                if (!string.IsNullOrEmpty(message))
                {
                    MessageBox.Show("安全验证加载失败：" + message, "原神便笺", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                Complete(null);
                Close();
            }
        }
        catch
        {
        }
    }

    private static string ReadString(JsonElement root, string name)
        => root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString() ?? ""
            : "";

    private void Complete(CaptchaResult? result)
    {
        if (_completed) return;
        _completed = true;
        _tcs.TrySetResult(result);
    }

    private void CaptchaWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        Complete(null);
    }

    private static string BuildHtml(VerificationChallenge challenge)
        => challenge.IsV4
            ? BuildV4Html(challenge.CaptchaId, challenge.RiskType)
            : BuildV3Html(challenge.Gt, challenge.Challenge);

    private const string SharedStyle = """
<style>
  html, body { height: 100%; margin: 0; background: #0f1722; color: #e6f0fc; font-family: "Microsoft YaHei UI", "Segoe UI", sans-serif; }
  body { display: flex; flex-direction: column; align-items: center; justify-content: center; padding: 16px; box-sizing: border-box; }
  #tip { font-size: 14px; color: #a9bdd6; margin-bottom: 14px; text-align: center; }
  #box { width: 100%; display: flex; justify-content: center; }
  #fail { display: none; margin-top: 14px; text-align: center; }
  button { background: #263b52; color: #f2f7ff; border: 0; border-radius: 7px; padding: 9px 16px; font-size: 14px; cursor: pointer; }
  button:hover { background: #35506d; }
</style>
""";

    private const string SharedScript = """
  var posted = false;
  function post(obj) {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage(JSON.stringify(obj));
    }
  }
  function fail(msg) {
    document.getElementById('tip').style.display = 'none';
    document.getElementById('fail').style.display = 'block';
    if (msg) document.getElementById('msg').textContent = msg;
  }
  function report(msg) {
    fail(msg);
    if (!posted) { posted = true; post({ type: 'error', message: msg }); }
  }
  function showCaptchaObj(captchaObj) {
    document.getElementById('tip').textContent = '请完成下方安全验证';
    document.getElementById('box').style.display = 'none';
    if (typeof captchaObj.showCaptcha === 'function') captchaObj.showCaptcha();
    else if (typeof captchaObj.verify === 'function') captchaObj.verify();
  }
  window.addEventListener('error', function (ev) {
    report('验证脚本加载失败：' + (ev && ev.message ? ev.message : '未知错误'));
  });
""";

    private static string BuildV4Html(string captchaId, string riskType)
    {
        var captchaIdJson = JsonSerializer.Serialize(captchaId);
        var riskTypeJson = JsonSerializer.Serialize(riskType);
        return $$"""
<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8"/>
<meta name="viewport" content="width=device-width, initial-scale=1"/>
<title>安全验证</title>
{{SharedStyle}}
</head>
<body>
<div id="tip">正在加载安全验证…</div>
<div id="box"></div>
<div id="fail"><div id="msg">验证组件加载失败，请关闭窗口后重试</div><br/><button onclick="post({type:'cancel'})">关闭</button></div>
<script src="https://static.geetest.com/v4/gt4.js"></script>
<script>
  var captchaId = {{captchaIdJson}}, riskType = {{riskTypeJson}};
{{SharedScript}}
  if (typeof initGeetest4 !== 'function') {
    report('极验 v4 脚本未加载');
  } else {
    var cfg = {
      captchaId: captchaId,
      product: 'bind',
      language: 'zho',
      timeout: 10000,
      protocol: 'https://',
      hideSuccess: true,
      mask: { outside: false, bgColor: 'rgba(0,0,0,0)' }
    };
    if (riskType) cfg.riskType = riskType;
    try {
      initGeetest4(cfg, function (captchaObj) {
        captchaObj.onReady(function () {
          showCaptchaObj(captchaObj);
        });
        captchaObj.onSuccess(function () {
          var r = captchaObj.getValidate();
          if (!r) return;
          posted = true;
          post({
            type: 'captcha',
            lot_number: r.lot_number,
            captcha_output: r.captcha_output,
            pass_token: r.pass_token,
            gen_time: r.gen_time
          });
        });
        captchaObj.onError(function (err) {
          report('验证组件出错：' + (err && (err.msg || err.code) ? (err.msg || err.code) : '未知错误'));
        });
        captchaObj.onClose(function () {
          if (!posted) { posted = true; post({ type: 'cancel' }); }
        });
      });
    } catch (e) {
      report('验证组件初始化失败：' + (e && e.message ? e.message : e));
    }
  }
</script>
</body>
</html>
""";
    }

    private static string BuildV3Html(string gt, string challenge)
    {
        var gtJson = JsonSerializer.Serialize(gt);
        var challengeJson = JsonSerializer.Serialize(challenge);
        return $$"""
<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8"/>
<meta name="viewport" content="width=device-width, initial-scale=1"/>
<title>安全验证</title>
{{SharedStyle}}
</head>
<body>
<div id="tip">正在加载安全验证…</div>
<div id="box"></div>
<div id="fail"><div id="msg">验证组件加载失败，请关闭窗口后重试</div><br/><button onclick="post({type:'cancel'})">关闭</button></div>
<script src="https://static.geetest.com/static/tools/gt.js"></script>
<script>
  var gt = {{gtJson}}, challenge = {{challengeJson}};
{{SharedScript}}
  if (typeof initGeetest !== 'function') {
    report('极验 v3 脚本未加载');
  } else {
    try {
      initGeetest({
        gt: gt,
        challenge: challenge,
        offline: false,
        new_captcha: true,
        product: 'bind',
        lang: 'zh-cn',
        width: '100%'
      }, function (captchaObj) {
        captchaObj.onReady(function () {
          document.getElementById('tip').textContent = '请完成下方安全验证';
          document.getElementById('box').style.display = 'none';
          if (typeof captchaObj.verify === 'function') captchaObj.verify();
          else if (typeof captchaObj.showCaptcha === 'function') captchaObj.showCaptcha();
        });
        captchaObj.onSuccess(function () {
          var r = captchaObj.getValidate();
          if (!r) return;
          posted = true;
          post({
            type: 'captcha',
            geetest_challenge: r.geetest_challenge,
            geetest_validate: r.geetest_validate,
            geetest_seccode: r.geetest_seccode
          });
        });
        captchaObj.onError(function (err) {
          report('验证组件出错：' + (err && (err.msg || err.code) ? (err.msg || err.code) : '未知错误'));
        });
        captchaObj.onClose(function () {
          if (!posted) { posted = true; post({ type: 'cancel' }); }
        });
      });
    } catch (e) {
      report('验证组件初始化失败：' + (e && e.message ? e.message : e));
    }
  }
</script>
</body>
</html>
""";
    }
}
