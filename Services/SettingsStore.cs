using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ReskyGIWidget.Models;

namespace ReskyGIWidget.Services;

public static class SettingsStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ReskyGIWidget.Cookie.v1");

    public static WidgetSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var settings = JsonSerializer.Deserialize<WidgetSettings>(File.ReadAllText(AppPaths.SettingsFile));
                if (settings is not null)
                {
                    Sanitize(settings);
                    return settings;
                }
            }
        }
        catch
        {
        }

        var fresh = new WidgetSettings();
        Sanitize(fresh);
        return fresh;
    }

    public static void Save(WidgetSettings settings)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            var tmp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, AppPaths.SettingsFile, true);
        }
        catch
        {
        }
    }

    private static void Sanitize(WidgetSettings settings)
    {
        settings.CookieProtected ??= "";
        settings.Uid ??= "";
        settings.Server ??= "";
        settings.Nickname ??= "";
        settings.HiddenComponents ??= new List<string>();
        var valid = new HashSet<string>(WidgetComponents.All.Select(c => c.Key), StringComparer.Ordinal);
        settings.HiddenComponents = settings.HiddenComponents
            .Where(k => valid.Contains(k))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (settings.RefreshMinutes != 0 &&
            settings.RefreshMinutes != 5 &&
            settings.RefreshMinutes != 30 &&
            settings.RefreshMinutes != 60 &&
            settings.RefreshMinutes != 1440)
        {
            settings.RefreshMinutes = 30;
        }
    }

    public static string ProtectCookie(string cookie)
    {
        var protectedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(cookie), Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(protectedBytes);
    }

    public static string? UnprotectCookie(string protectedValue)
    {
        try
        {
            var bytes = Convert.FromBase64String(protectedValue);
            var plain = ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return null;
        }
    }
}
