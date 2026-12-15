using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace ReskyGIWidget.Services;

public enum QrState
{
    Waiting,
    Scanned,
    Confirmed,
    Expired,
    Error,
}

public sealed class QrSession
{
    public string Ticket { get; init; } = "";
    public string Url { get; init; } = "";
}

public sealed class QrPollResult
{
    public QrState State { get; init; }
    public string Message { get; init; } = "";
    public string Stoken { get; init; } = "";
    public string Aid { get; init; } = "";
    public string Mid { get; init; } = "";
    public string Nickname { get; init; } = "";
}

public sealed class QrExchangeResult
{
    public string Cookie { get; init; } = "";
    public string Stoken { get; init; } = "";
    public string Aid { get; init; } = "";
    public string Mid { get; init; } = "";
    public string Nickname { get; init; } = "";
}

public sealed class QrLoginService
{
    private const string BaseUrl = "https://passport-api.mihoyo.com";
    private const string QrSalt = "xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs";
    private const string ExchangeSalt = "JwYDpKvLj6MrMqqYU6jTKF17KNO2PXoS";
    private const string AndroidUa = "Mozilla/5.0 (Linux; Android 14; 23127PN0CC Build/UKQ1.231108.001; wv) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/126.0.0.0 Mobile Safari/537.36 miHoYoBBS/2.120.0";

    public async Task<QrSession> CreateQrAsync(DeviceFingerprint fp, CancellationToken ct = default)
    {
        const string body = "{}";
        var headers = BuildHeaders(fp, 3, DeviceProfile.AppVersion, DeviceProfile.AppVersion, DeviceProfile.AppVersion, null);
        headers["DS"] = MiHoYoSign.CreateDs(QrSalt, body, "");
        var (_, text) = await SendAsync(
            BaseUrl + "/account/ma-cn-passport/app/createQRLogin",
            headers,
            body,
            ct).ConfigureAwait(false);

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            int code = GetInt(root, "retcode", -1);
            string message = GetString(root, "message");
            if (code != 0)
                throw new InvalidOperationException($"创建二维码失败：{(string.IsNullOrEmpty(message) ? "retcode " + code : message)}");
            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("创建二维码响应缺少 data");
            var url = GetString(data, "url");
            var ticket = GetString(data, "ticket");
            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(ticket))
                throw new InvalidOperationException("创建二维码响应缺少 url/ticket");
            return new QrSession { Ticket = ticket, Url = url };
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("创建二维码响应解析失败：" + ex.Message);
        }
    }

    public async Task<QrPollResult> QueryStatusAsync(string ticket, DeviceFingerprint fp, CancellationToken ct = default)
    {
        var body = "{\"ticket\":" + JsonSerializer.Serialize(ticket) + "}";
        var headers = BuildHeaders(fp, 3, DeviceProfile.AppVersion, DeviceProfile.AppVersion, DeviceProfile.AppVersion, null);
        headers["DS"] = MiHoYoSign.CreateDs(QrSalt, body, "");
        var (_, text) = await SendAsync(
            BaseUrl + "/account/ma-cn-passport/app/queryQRLoginStatus",
            headers,
            body,
            ct).ConfigureAwait(false);

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            int code = GetInt(root, "retcode", -1);
            string message = GetString(root, "message");
            if (code == -106) return new QrPollResult { State = QrState.Expired, Message = "二维码已过期" };
            if (code != 0)
                return new QrPollResult { State = QrState.Error, Message = string.IsNullOrEmpty(message) ? $"retcode {code}" : message };
            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                return new QrPollResult { State = QrState.Error, Message = "查询二维码状态响应缺少 data" };

            string status = GetString(data, "status");
            switch (status.ToLowerInvariant())
            {
                case "init":
                case "created":
                case "waiting":
                case "":
                    return new QrPollResult { State = QrState.Waiting, Message = "等待扫码" };
                case "scanned":
                    return new QrPollResult { State = QrState.Scanned, Message = "已扫码" };
                case "expired":
                    return new QrPollResult { State = QrState.Expired, Message = "二维码已过期" };
                case "confirmed":
                {
                    var stoken = ExtractStoken(data);
                    if (string.IsNullOrEmpty(stoken))
                        return new QrPollResult { State = QrState.Error, Message = "已确认但未返回 stoken" };
                    string aid = GetString(data, "aid");
                    string mid = GetString(data, "mid");
                    string nickname = "";
                    if (data.TryGetProperty("user_info", out var userInfo) && userInfo.ValueKind == JsonValueKind.Object)
                    {
                        aid = FirstNonEmpty(aid, ReadAccountId(userInfo));
                        mid = FirstNonEmpty(mid, ReadMid(userInfo));
                        nickname = FirstNonEmpty(GetString(userInfo, "nickname"), GetString(userInfo, "nick"));
                    }
                    aid = FirstNonEmpty(aid, ReadAccountId(data));
                    mid = FirstNonEmpty(mid, ReadMid(data));
                    return new QrPollResult
                    {
                        State = QrState.Confirmed,
                        Message = "已确认",
                        Stoken = stoken,
                        Aid = aid,
                        Mid = mid,
                        Nickname = nickname,
                    };
                }
                default:
                    return new QrPollResult { State = QrState.Waiting, Message = status };
            }
        }
        catch (Exception ex)
        {
            return new QrPollResult { State = QrState.Error, Message = "解析二维码状态失败：" + ex.Message };
        }
    }

    public async Task<QrExchangeResult> ExchangeAsync(QrPollResult poll, DeviceFingerprint fp, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(poll.Stoken))
            throw new InvalidOperationException("缺少 stoken，无法换取登录凭证");

        string aid = poll.Aid;
        string mid = poll.Mid;
        string nickname = poll.Nickname;

        async Task<string> ExchangeOne(int dstTokenType)
        {
            var body = "{\"dst_token_type\":" + dstTokenType
                       + ",\"src_token\":{\"token\":" + JsonSerializer.Serialize(poll.Stoken)
                       + ",\"token_type\":1},\"mid\":" + JsonSerializer.Serialize(mid) + "}";
            var headers = BuildHeaders(
                fp,
                2,
                DeviceProfile.AppVersion,
                DeviceProfile.SdkVersion,
                DeviceProfile.SdkVersion,
                Guid.NewGuid().ToString("D"));
            headers["DS"] = MiHoYoSign.CreateDs(ExchangeSalt, body, "");
            var (_, text) = await SendAsync(
                BaseUrl + "/account/ma-cn-session/app/exchange",
                headers,
                body,
                ct).ConfigureAwait(false);

            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            int code = GetInt(root, "retcode", -1);
            string message = GetString(root, "message");
            if (code != 0)
                throw new InvalidOperationException(
                    $"换取登录凭证失败（类型 {dstTokenType}）：{(string.IsNullOrEmpty(message) ? "retcode " + code : message)}");
            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("换取登录凭证响应缺少 data");

            if (data.TryGetProperty("user_info", out var userInfo) && userInfo.ValueKind == JsonValueKind.Object)
            {
                aid = FirstNonEmpty(aid, ReadAccountId(userInfo));
                mid = FirstNonEmpty(mid, ReadMid(userInfo));
                var n = GetString(userInfo, "nickname");
                if (string.IsNullOrEmpty(n)) n = GetString(userInfo, "nick");
                if (!string.IsNullOrEmpty(n)) nickname = n;
            }
            aid = FirstNonEmpty(aid, ReadAccountId(data));
            mid = FirstNonEmpty(mid, ReadMid(data));

            var token = ExtractToken(data);
            if (string.IsNullOrEmpty(token))
                throw new InvalidOperationException("换取登录凭证响应缺少 token");
            return token;
        }

        var ltoken = await ExchangeOne(2).ConfigureAwait(false);
        var cookieToken = await ExchangeOne(4).ConfigureAwait(false);
        var cookie = BuildCookie(aid, mid, poll.Stoken, ltoken, cookieToken);
        return new QrExchangeResult
        {
            Cookie = cookie,
            Stoken = poll.Stoken,
            Aid = aid,
            Mid = mid,
            Nickname = nickname,
        };
    }

    private static Dictionary<string, string> BuildHeaders(
        DeviceFingerprint fp,
        int clientType,
        string appVersion,
        string sdkVersion,
        string accountVersion,
        string? lifecycleId)
    {
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json, text/plain, */*",
            ["User-Agent"] = AndroidUa,
            ["x-rpc-app_id"] = DeviceProfile.AppId,
            ["x-rpc-app_version"] = appVersion,
            ["x-rpc-client_type"] = clientType.ToString(),
            ["x-rpc-device_id"] = fp.DeviceId,
            ["x-rpc-device_fp"] = fp.Fp,
            ["x-rpc-device_name"] = DeviceProfile.DeviceName,
            ["x-rpc-device_model"] = DeviceProfile.DeviceModel,
            ["x-rpc-sys_version"] = DeviceProfile.SysVersion,
            ["x-rpc-channel"] = DeviceProfile.Channel,
            ["x-rpc-language"] = "zh-cn",
            ["x-rpc-game_biz"] = "bbs_cn",
            ["x-rpc-sdk_version"] = sdkVersion,
            ["x-rpc-account_version"] = accountVersion,
        };
        if (!string.IsNullOrEmpty(lifecycleId)) headers["x-rpc-lifecycle_id"] = lifecycleId;
        return headers;
    }

    private static async Task<(int Status, string Body)> SendAsync(
        string url,
        Dictionary<string, string> headers,
        string body,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        foreach (var kv in headers)
        {
            if (string.Equals(kv.Key, "Content-Type", StringComparison.OrdinalIgnoreCase)) continue;
            request.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
        }
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await HttpClientHolder.Client
            .SendAsync(request, HttpCompletionOption.ResponseContentRead, ct)
            .ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ((int)response.StatusCode, text);
    }

    private static string ExtractStoken(JsonElement data)
    {
        if (data.TryGetProperty("token", out var token) && token.ValueKind == JsonValueKind.String)
            return token.GetString() ?? "";
        if (data.TryGetProperty("tokens", out var tokens) && tokens.ValueKind == JsonValueKind.Array)
        {
            string fallback = "";
            foreach (var item in tokens.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var value = GetString(item, "token");
                if (string.IsNullOrEmpty(value)) continue;
                if (GetInt(item, "token_type", 0) == 1) return value;
                if (string.IsNullOrEmpty(fallback)) fallback = value;
            }
            if (!string.IsNullOrEmpty(fallback)) return fallback;
        }
        if (data.TryGetProperty("stoken", out var stoken) && stoken.ValueKind == JsonValueKind.String)
            return stoken.GetString() ?? "";
        return "";
    }

    private static string ExtractToken(JsonElement data)
    {
        if (data.TryGetProperty("token", out var token))
        {
            if (token.ValueKind == JsonValueKind.String) return token.GetString() ?? "";
            if (token.ValueKind == JsonValueKind.Object)
            {
                var value = GetString(token, "token");
                if (!string.IsNullOrEmpty(value)) return value;
            }
        }
        foreach (var key in new[] { "ltoken", "cookie_token", "ltoken_v2", "cookie_token_v2" })
        {
            if (data.TryGetProperty(key, out var item) && item.ValueKind == JsonValueKind.String)
                return item.GetString() ?? "";
        }
        return "";
    }

    private static string BuildCookie(string aid, string mid, string stoken, string ltoken, string cookieToken)
    {
        var parts = new List<string>();
        void Add(string key, string value)
        {
            if (!string.IsNullOrEmpty(value)) parts.Add(key + "=" + value);
        }
        Add("account_id_v2", aid);
        Add("cookie_token_v2", cookieToken);
        Add("ltoken_v2", ltoken);
        Add("ltuid_v2", aid);
        Add("account_mid_v2", mid);
        Add("ltmid_v2", mid);
        Add("account_id", aid);
        Add("cookie_token", cookieToken);
        Add("ltoken", ltoken);
        Add("ltuid", aid);
        Add("mid", mid);
        Add("stoken", stoken);
        Add("stuid", aid);
        return string.Join("; ", parts);
    }

    private static int GetInt(JsonElement root, string name, int fallback)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var element))
            return fallback;
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var number))
            return number;
        if (element.ValueKind == JsonValueKind.String && int.TryParse(element.GetString(), out var parsed))
            return parsed;
        return fallback;
    }

    private static string GetString(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var element))
            return "";
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString() ?? "",
            JsonValueKind.Number => element.GetRawText(),
            _ => "",
        };
    }

    private static string FirstNonEmpty(string a, string b)
        => string.IsNullOrEmpty(a) ? b : a;

    private static string ReadAccountId(JsonElement obj)
    {
        foreach (var key in new[] { "aid", "account_id", "account_id_v2", "ltuid", "ltuid_v2", "stuid" })
        {
            var value = GetString(obj, key);
            if (!string.IsNullOrEmpty(value)) return value;
        }
        return "";
    }

    private static string ReadMid(JsonElement obj)
    {
        foreach (var key in new[] { "mid", "account_mid_v2", "ltmid_v2", "ltmid" })
        {
            var value = GetString(obj, key);
            if (!string.IsNullOrEmpty(value)) return value;
        }
        return "";
    }
}
