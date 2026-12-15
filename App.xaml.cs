using System.Threading;
using System.Windows;
using System.Windows.Threading;
using ReskyGIWidget.Models;
using ReskyGIWidget.Services;
using ReskyGIWidget.Views;

namespace ReskyGIWidget;

public partial class App : Application
{
    private Mutex? _instanceMutex;
    private bool _ownsMutex;

    public static WidgetSettings Settings { get; set; } = new();
    public static DeviceFingerprint Fingerprint { get; } = new();
    public static MiHoYoApi Api { get; } = new();
    public static QrLoginService QrLogin { get; } = new();

    public static void SaveSettings() => SettingsStore.Save(Settings);

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            LogError(args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            LogError(args.ExceptionObject as Exception);

        try
        {
            base.OnStartup(e);
            _instanceMutex = new Mutex(true, @"Local\ReskyGIWidget.SingleInstance", out _ownsMutex);
            if (!_ownsMutex)
            {
                Shutdown();
                return;
            }

            Settings = SettingsStore.Load();
            _ = StartupManager.ApplyAsync(Settings.StartWithWindows);
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            LogError(ex);
            Shutdown(1);
        }
    }

    public static void LogError(Exception? ex)
    {
        if (ex is null) return;
        try
        {
            System.IO.Directory.CreateDirectory(AppPaths.DataDirectory);
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(AppPaths.DataDirectory, "error.log"),
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + ex + Environment.NewLine);
        }
        catch
        {
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_ownsMutex)
        {
            try { _instanceMutex?.ReleaseMutex(); } catch { }
        }
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
