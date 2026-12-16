using System.Text.Json.Serialization;

namespace ReskyGIWidget.Models;

public sealed class WidgetSettings
{
    public string CookieProtected { get; set; } = "";
    public string Uid { get; set; } = "";
    public string Server { get; set; } = "";
    public string Nickname { get; set; } = "";
    public int Level { get; set; }

    public int RefreshMinutes { get; set; } = 30;
    public bool StartWithWindows { get; set; } = true;
    public bool DesktopLayer { get; set; } = false;
    public List<string> HiddenComponents { get; set; } = new();

    public int WindowX { get; set; } = int.MinValue;
    public int WindowY { get; set; } = int.MinValue;

    [JsonIgnore] public bool HasCookie => !string.IsNullOrWhiteSpace(CookieProtected);
    [JsonIgnore] public bool HasRole => !string.IsNullOrWhiteSpace(Uid) && !string.IsNullOrWhiteSpace(Server);
}

public sealed record WidgetComponentInfo(string Key, string Title);

public static class WidgetComponents
{
    public static readonly WidgetComponentInfo[] All =
    {
        new("resin", "原粹树脂"),
        new("commissions", "每日委托"),
        new("weekly", "周本减免"),
        new("expeditions", "探索派遣"),
        new("home", "洞天宝钱"),
        new("transformer", "参量质变仪"),
    };
}
