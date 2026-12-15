using System.Security.Cryptography;
using System.Text;

namespace ReskyGIWidget.Services;

public static class MiHoYoSign
{
    /// <summary>
    /// miHoYo v2 DS signature: t,r,md5(salt=..&amp;t=..&amp;r=..[&amp;b=body&amp;q=query | &amp;q=query]).
    /// </summary>
    public static string CreateDs(string salt, string? body, string? query)
    {
        long t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int r = Random.Shared.Next(100001, 200001);
        var raw = new StringBuilder();
        raw.Append("salt=").Append(salt).Append("&t=").Append(t).Append("&r=").Append(r);
        if (body is not null)
        {
            raw.Append("&b=").Append(body).Append("&q=").Append(query ?? "");
        }
        else if (!string.IsNullOrEmpty(query))
        {
            raw.Append("&q=").Append(query);
        }

        var hash = MD5.HashData(Encoding.UTF8.GetBytes(raw.ToString()));
        return $"{t},{r},{Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    /// <summary>
    /// miHoYo v1 DS signature: t,r,md5(salt=..&amp;t=..&amp;r=..) with a 6-char alphanumeric r.
    /// Used by the web/account APIs (e.g. getUserGameRolesByCookie) with the rotating engine salt.
    /// </summary>
    public static string CreateDs1(string salt)
    {
        const string alphabet = "abcdefghijklmnopqrstuvwxyz0123456789";
        long t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var r = new char[6];
        for (int i = 0; i < r.Length; i++)
        {
            r[i] = alphabet[Random.Shared.Next(alphabet.Length)];
        }
        var rs = new string(r);
        var raw = $"salt={salt}&t={t}&r={rs}";
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(raw));
        return $"{t},{rs},{Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    public static string SortQuery(IEnumerable<KeyValuePair<string, string>> parameters)
    {
        return string.Join("&", parameters
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
    }
}
