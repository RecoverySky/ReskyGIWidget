namespace ReskyGIWidget.Services;

public static class DeviceIdentity
{
    public static string New() => Guid.NewGuid().ToString("D");

    public static string Normalize(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && Guid.TryParse(value.Trim(), out var guid))
            return guid.ToString("D");
        return New();
    }
}
