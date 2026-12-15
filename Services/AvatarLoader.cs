using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReskyGIWidget.Services;

/// <summary>
/// 下载并缓存探索派遣角色的侧头像（avatar_side_icon）。
/// 内存缓存 + 磁盘缓存（%LOCALAPPDATA%\ReskyGIWidget\avatars），刷新时不会重复下载。
/// </summary>
internal static class AvatarLoader
{
    private static readonly ConcurrentDictionary<string, ImageSource> Cache = new();

    public static async Task<ImageSource?> LoadAsync(string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) return null;
        if (Cache.TryGetValue(url, out var cached)) return cached;

        try
        {
            var dir = Path.Combine(AppPaths.DataDirectory, "avatars");
            var file = Path.Combine(dir, Hash(url) + ".png");
            byte[]? bytes = null;
            if (File.Exists(file))
            {
                try { bytes = await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false); }
                catch { bytes = null; }
            }

            if (bytes is null || bytes.Length == 0)
            {
                bytes = await HttpClientHolder.Client.GetByteArrayAsync(uri, ct).ConfigureAwait(false);
                if (bytes.Length > 0)
                {
                    try
                    {
                        Directory.CreateDirectory(dir);
                        await File.WriteAllBytesAsync(file, bytes, ct).ConfigureAwait(false);
                    }
                    catch { /* 缓存写入失败不影响显示 */ }
                }
            }

            if (bytes is null || bytes.Length == 0) return null;

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = new MemoryStream(bytes);
            bitmap.EndInit();
            bitmap.Freeze();
            Cache[url] = bitmap;
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private static string Hash(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).Substring(0, 24);
}
