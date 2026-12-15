using System.IO;

namespace ReskyGIWidget.Services;

public static class AppPaths
{
    public static string DataDirectory { get; } = EnsureDirectory();
    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public static string DeviceFile => Path.Combine(DataDirectory, "device.json");
    public static string WebView2Directory => Path.Combine(DataDirectory, "WebView2");
    public static string CaptchaDirectory => Path.Combine(DataDirectory, "captcha");

    private static string EnsureDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var legacy = Path.Combine(localAppData, "ReskyGIWidget");

        if (PackageInfo.IsPackaged && PackageInfo.PackageFamilyName.Length > 0)
        {
            // 打包版使用 MSIX 的 LocalState 目录，同时首次启动时迁移绿色版的数据。
            var dir = Path.Combine(localAppData, "Packages", PackageInfo.PackageFamilyName, "LocalState");
            Directory.CreateDirectory(dir);
            MigrateLegacy(legacy, dir);
            return dir;
        }

        Directory.CreateDirectory(legacy);
        return legacy;
    }

    private static void MigrateLegacy(string legacy, string target)
    {
        try
        {
            if (!Directory.Exists(legacy)) return;
            if (File.Exists(Path.Combine(target, "settings.json"))) return;

            foreach (var name in new[] { "settings.json", "device.json" })
            {
                var source = Path.Combine(legacy, name);
                if (File.Exists(source))
                {
                    File.Copy(source, Path.Combine(target, name), false);
                }
            }

            var legacyAvatars = Path.Combine(legacy, "avatars");
            if (Directory.Exists(legacyAvatars))
            {
                var targetAvatars = Path.Combine(target, "avatars");
                Directory.CreateDirectory(targetAvatars);
                foreach (var file in Directory.EnumerateFiles(legacyAvatars))
                {
                    File.Copy(file, Path.Combine(targetAvatars, Path.GetFileName(file)), false);
                }
            }
        }
        catch
        {
            // 迁移失败不影响运行，保持首次启动的空状态。
        }
    }
}
