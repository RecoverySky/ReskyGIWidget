using System.Runtime.InteropServices;
using System.Text;

namespace ReskyGIWidget.Services;

/// <summary>
/// 检测当前进程是否以 MSIX 包身份运行，并取得包族名。
/// </summary>
public static class PackageInfo
{
    private const int AppModelErrorNoPackage = 15700;
    private const int ErrorInsufficientBuffer = 122;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, StringBuilder? packageFullName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFamilyName(ref uint packageFamilyNameLength, StringBuilder? packageFamilyName);

    public static bool IsPackaged { get; } = Detect();
    public static string PackageFamilyName { get; } = GetFamilyName();

    private static bool Detect()
    {
        uint length = 0;
        var result = GetCurrentPackageFullName(ref length, null);
        return result == ErrorInsufficientBuffer;
    }

    private static string GetFamilyName()
    {
        if (!IsPackaged) return "";
        uint length = 0;
        var result = GetCurrentPackageFamilyName(ref length, null);
        if (result != ErrorInsufficientBuffer || length == 0) return "";
        var buffer = new StringBuilder((int)length);
        result = GetCurrentPackageFamilyName(ref length, buffer);
        return result == 0 ? buffer.ToString() : "";
    }
}
