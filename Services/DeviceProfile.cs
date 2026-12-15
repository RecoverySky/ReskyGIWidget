using System.Security.Cryptography;
using System.Text;

namespace ReskyGIWidget.Services;

/// <summary>
/// Stable, realistic Android device attributes used for the bbs_cn firmware
/// fingerprint payload and for the x-rpc-* request headers.
/// </summary>
public static class DeviceProfile
{
    public const string AppVersion = "2.120.0";
    public const string SdkVersion = "2.44.0";
    public const string Channel = "miyousheluodi";
    public const string AppId = "bll8iq97cem8";
    public const string DeviceName = "23127PN0CC";
    public const string DeviceModel = "23127PN0CC";
    public const string SysVersion = "14";
    public const string PackageName = "com.mihoyo.hyperion";

    public static Dictionary<string, string> BuildExtFields(string deviceId)
    {
        static string Hex(string device, string salt, int chars)
        {
            var hash = MD5.HashData(Encoding.UTF8.GetBytes(device + "|" + salt));
            var hex = Convert.ToHexString(hash).ToLowerInvariant();
            return hex[..chars];
        }

        static string Digits(string device, string salt, int min, int max)
        {
            var hash = MD5.HashData(Encoding.UTF8.GetBytes(device + "|" + salt));
            var value = Math.Abs(BitConverter.ToInt32(hash, 0));
            return (min + value % (max - min + 1)).ToString();
        }

        return new Dictionary<string, string>
        {
            ["oaid"] = Hex(deviceId, "oaid", 32),
            ["vaid"] = Hex(deviceId, "vaid", 16),
            ["aaid"] = Hex(deviceId, "aaid", 16),
            ["androidId"] = Hex(deviceId, "android", 16),
            ["serialNumber"] = Hex(deviceId, "serial", 8).ToUpperInvariant(),
            ["board"] = "kalama",
            ["phoneBrand"] = "Xiaomi",
            ["hardware"] = "qcom",
            ["cpuType"] = "8Gen3",
            ["deviceType"] = "phone",
            ["display"] = "UKQ1.231108.001",
            ["hostname"] = "localhost",
            ["manufacturer"] = "Xiaomi",
            ["productName"] = "houji",
            ["model"] = DeviceModel,
            ["deviceInfo"] = "Xiaomi/houji/houji:14/UKQ1.231108.001/12345678:user/release-keys",
            ["sdkVersion"] = "34",
            ["osVersion"] = SysVersion,
            ["devId"] = Hex(deviceId, "devid", 16),
            ["buildTags"] = "release-keys",
            ["buildType"] = "user",
            ["buildUser"] = "builder",
            ["buildTime"] = "1699420800000",
            ["screenSize"] = "3200x1440",
            ["networkType"] = "wifi",
            ["vendor"] = "Xiaomi",
            ["romCapacity"] = "536870912000",
            ["romRemain"] = "298000000000",
            ["ramCapacity"] = "17179869184",
            ["ramRemain"] = "7800000000",
            ["appMemory"] = "2147483648",
            ["accelerometer"] = "0.031,0.014,9.782",
            ["magnetometer"] = "12.3,45.6,-78.9",
            ["gyroscope"] = "0.01,-0.02,0.03",
            ["isRoot"] = "0",
            ["debugStatus"] = "0",
            ["proxyStatus"] = "0",
            ["emulatorStatus"] = "0",
            ["isTablet"] = "0",
            ["simState"] = "5",
            ["ui_mode"] = "1",
            ["sdCapacity"] = "128000000000",
            ["sdRemain"] = "118000000000",
            ["hasKeyboard"] = "0",
            ["isMockLocation"] = "0",
            ["ringMode"] = "2",
            ["isAirMode"] = "0",
            ["batteryStatus"] = "85",
            ["chargeStatus"] = "0",
            ["appInstallTimeDiff"] = Digits(deviceId, "install", 100000000, 500000000),
            ["appUpdateTimeDiff"] = Digits(deviceId, "update", 10000000, 90000000),
            ["deviceName"] = DeviceName,
            ["packageName"] = PackageName,
            ["packageVersion"] = AppVersion,
        };
    }
}
