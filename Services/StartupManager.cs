using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using Windows.ApplicationModel;

namespace ReskyGIWidget.Services;

public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ReskyGIWidget";
    public const string PackagedTaskId = "ReskyGIWidgetStartup";

    private static string StartupCmdPath
    {
        get
        {
            var folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            return Path.Combine(folder, "ReskyGIWidget.cmd");
        }
    }

    public static async Task ApplyAsync(bool enable)
    {
        if (PackageInfo.IsPackaged)
        {
            try
            {
                var task = await StartupTask.GetAsync(PackagedTaskId);
                if (enable)
                {
                    // 用户可能在系统启动项设置中禁用了开机自启，RequestEnableAsync 的返回值可反映实际状态。
                    await task.RequestEnableAsync();
                }
                else
                {
                    task.Disable();
                }
                return;
            }
            catch
            {
                // 打包环境调用失败时退回注册表方式。
            }
        }

        ApplyPortable(enable);
    }

    private static void ApplyPortable(bool enable)
    {
        var exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? "";
        if (string.IsNullOrWhiteSpace(exe)) return;

        bool registryOk = false;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (key is not null)
            {
                if (enable) key.SetValue(ValueName, "\"" + exe + "\"");
                else key.DeleteValue(ValueName, false);
                registryOk = true;
            }
        }
        catch
        {
        }

        try
        {
            if (enable && !registryOk)
            {
                File.WriteAllText(StartupCmdPath, "@echo off\r\nstart \"\" \"" + exe + "\"\r\n");
            }
            else if (!enable)
            {
                if (File.Exists(StartupCmdPath)) File.Delete(StartupCmdPath);
            }
            else if (registryOk && File.Exists(StartupCmdPath))
            {
                File.Delete(StartupCmdPath);
            }
        }
        catch
        {
        }
    }
}
