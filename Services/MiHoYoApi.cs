using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ReskyGIWidget.Models;

namespace ReskyGIWidget.Services;

public sealed class ApiResponse<T>
{
    public int Retcode { get; set; }
    public string Message { get; set; } = "";
    public T? Data { get; set; }
    public bool IsOk => Retcode == 0;
    public bool NeedsVerification => Retcode == 5003 || Retcode == 1034;
}

public sealed class VerificationChallenge
{
    // Geetest v4 (current MiHoYo flow): createVerification returns captcha_id/offline/risk_type.
    [JsonPropertyName("captcha_id")] public string CaptchaId { get; set; } = "";
    [JsonPropertyName("risk_type")] public string RiskType { get; set; } = "";
    // The server sends offline as 0/1 (number), not a JSON boolean; keep it as int
    // so System.Text.Json does not fail the whole challenge response.
    [JsonPropertyName("offline")] public int Offline { get; set; }
    // Legacy Geetest v3 fields (kept for compatibility with older responses).
    [JsonPropertyName("gt")] public string Gt { get; set; } = "";
    [JsonPropertyName("challenge")] public string Challenge { get; set; } = "";
    public bool IsV4 => !string.IsNullOrEmpty(CaptchaId);
}

public sealed class VerifyVerificationData
{
    [JsonPropertyName("challenge")] public string Challenge { get; set; } = "";
}

internal sealed class RoleListData
{
    [JsonPropertyName("list")] public List<RoleDto>? List { get; set; }
}

internal sealed class RoleDto
{
    [JsonPropertyName("uid")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string Uid { get; set; } = "";
    [JsonPropertyName("game_uid")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string GameUid { get; set; } = "";
    [JsonPropertyName("nickname")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string Nickname { get; set; } = "";
    [JsonPropertyName("role_name")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string RoleName { get; set; } = "";
    [JsonPropertyName("level")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string Level { get; set; } = "";
    [JsonPropertyName("region")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string Region { get; set; } = "";
    [JsonPropertyName("game_biz")]
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string GameBiz { get; set; } = "";
}

public sealed class MiHoYoApi
{
    private const string WebUa = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36 miHoYoBBS/2.120.0";
    private const string AndroidUa = "Mozilla/5.0 (Linux; Android 14; 23127PN0CC Build/UKQ1.231108.001; wv) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/126.0.0.0 Mobile Safari/537.36 miHoYoBBS/2.120.0";
    private const string DailyNoteUrl = "https://api-takumi-record.mihoyo.com/game_record/app/genshin/api/dailyNote";
    private const string BbsBase = "https://bbs-api.miyoushe.com";
    private const string WebSalt = "xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs";
    private const string WebSalt2 = "DlOUwIupfU6YespEUWDJmXtutuXV6owG";
    private const string AppSalt = "JwYDpKvLj6MrMqqYU6jTKF17KNO2PXoS";
    private const string RoleSalt = "24cf11fb14a84f0683e7cadf7c788ba2";
    private const string BbsSalt = "t0qEgfub6cvueAPgR5m9aQWWVciEer7v";
    // Rotating engine salts (paired app version 2.117.0 in the reference implementation).
    private const string WebSaltV1 = "4751cb5557bfad5e249e58462c39fb0a";
    private const string AppSaltV1 = "9c7b896d7483e9070b27c55f1959c4d5";
    private const string AppVersionV1 = "2.117.0";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Last role-detection diagnostic (kept for the UI so failures are not silent).</summary>
    public string LastRoleError { get; private set; } = "";

    private static readonly (int ClientType, string Salt, bool SignQuery, bool Ds1, string? AppVersion)[] DailyNoteCandidates =
    {
        (5, WebSalt, true, false, null),
        (5, WebSalt, false, false, null),
        (5, WebSalt2, true, false, null),
        (2, AppSalt, true, false, null),
        (5, WebSaltV1, false, true, AppVersionV1),
        (2, AppSaltV1, false, true, AppVersionV1),
    };

    public async Task<ApiResponse<DailyNote>> GetDailyNoteAsync(
        string cookie,
        string uid,
        string server,
        DeviceFingerprint fingerprint,
        IReadOnlyDictionary<string, string>? extraHeaders = null,
        CancellationToken ct = default)
    {
        var query = MiHoYoSign.SortQuery(new Dictionary<string, string>
        {
            ["role_id"] = uid,
            ["server"] = server,
        });
        var url = DailyNoteUrl + "?" + query;
        ApiResponse<DailyNote>? last = null;
        foreach (var candidate in DailyNoteCandidates)
        {
            var headers = BuildDailyNoteHeaders(cookie, fingerprint, candidate.ClientType, candidate.AppVersion);
            if (extraHeaders is not null)
            {
                foreach (var kv in extraHeaders) headers[kv.Key] = kv.Value;
            }
            headers["DS"] = candidate.Ds1
                ? MiHoYoSign.CreateDs1(candidate.Salt)
                : MiHoYoSign.CreateDs(candidate.Salt, null, candidate.SignQuery ? query : null);
            var (status, body) = await SendGetAsync(url, headers, ct).ConfigureAwait(false);
            var response = ParseResponse<DailyNote>(status, body);
            if (response.IsOk || response.NeedsVerification) return response;
            if (response.Retcode is 10001 or -100 or -101) return response;
            last = response;
        }
        return last ?? new ApiResponse<DailyNote> { Retcode = -1, Message = "请求失败" };
    }

    public async Task<List<GameRole>> DetectRolesAsync(string cookie, DeviceFingerprint fingerprint, CancellationToken ct = default)
    {
        LastRoleError = "";
        var attempts = new (bool ByStoken, int ClientType, string Salt, bool Ds1, string AppVersion, string? Query)[]
        {
            // Current web endpoints use v1 DS with the rotating web engine salt.
            (false, 5, WebSaltV1, true, AppVersionV1, "game_biz=hk4e_cn"),
            // Stable x6 DS2 salt fallback.
            (false, 5, BbsSalt, false, DeviceProfile.AppVersion, "game_biz=hk4e_cn"),
            // Legacy web DS2 salt.
            (false, 5, WebSalt, false, DeviceProfile.AppVersion, "game_biz=hk4e_cn"),
            // stoken endpoint (API_TAKUMI) with the rotating app engine salt.
            (true, 2, AppSaltV1, true, AppVersionV1, "game_biz=hk4e_cn"),
            (true, 2, BbsSalt, false, DeviceProfile.AppVersion, "game_biz=hk4e_cn"),
            (true, 5, WebSaltV1, true, AppVersionV1, "game_biz=hk4e_cn"),
        };

        var errors = new List<string>();
        foreach (var a in attempts)
        {
            var query = a.Query ?? "";
            var url = a.ByStoken
                ? "https://api-takumi.miyoushe.com/binding/api/getUserGameRolesByStoken"
                : "https://api-takumi.mihoyo.com/binding/api/getUserGameRolesByCookie";
            if (!string.IsNullOrEmpty(query)) url += "?" + query;

            try
            {
                var headers = BuildApiHeaders(cookie, fingerprint, a.ClientType, a.AppVersion);
                headers["DS"] = a.Ds1
                    ? MiHoYoSign.CreateDs1(a.Salt)
                    : MiHoYoSign.CreateDs(a.Salt, null, query);
                var (status, body) = await SendGetAsync(url, headers, ct).ConfigureAwait(false);
                var response = ParseResponse<RoleListData>(status, body);
                if (response.IsOk)
                {
                    var roles = MapRoles(response.Data);
                    if (roles.Count > 0)
                    {
                        LastRoleError = "";
                        return roles;
                    }
                    errors.Add($"{(a.ByStoken ? "stoken" : "cookie")}/{a.ClientType}/{a.Salt[..6]}：接口成功但 0 个国服角色");
                }
                else
                {
                    errors.Add($"{(a.ByStoken ? "stoken" : "cookie")}/{a.ClientType}/{a.Salt[..6]}：{response.Retcode} {response.Message}");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors.Add($"{(a.ByStoken ? "stoken" : "cookie")}/{a.ClientType}：{ex.Message}");
            }
        }

        LastRoleError = string.Join("；", errors);
        return new List<GameRole>();
    }

    private static List<GameRole> MapRoles(RoleListData? data)
    {
        var roles = new List<GameRole>();
        if (data?.List is null) return roles;
        foreach (var role in data.List)
        {
            var gameBiz = role.GameBiz ?? "";
            var region = role.Region ?? "";
            bool isGenshin = string.IsNullOrEmpty(gameBiz) ||
                             gameBiz.StartsWith("hk4e", StringComparison.OrdinalIgnoreCase);
            bool isCn = region.StartsWith("cn_", StringComparison.OrdinalIgnoreCase) ||
                        gameBiz.EndsWith("_cn", StringComparison.OrdinalIgnoreCase);
            if (!isGenshin || !isCn) continue;
            var uid = !string.IsNullOrEmpty(role.Uid) ? role.Uid : role.GameUid;
            if (string.IsNullOrEmpty(uid)) continue;
            _ = int.TryParse(role.Level, out var level);
            roles.Add(new GameRole
            {
                Uid = uid,
                Nickname = !string.IsNullOrEmpty(role.Nickname) ? role.Nickname : role.RoleName,
                Level = level,
                Region = region,
                GameBiz = gameBiz,
            });
        }
        return roles;
    }

    public async Task<ApiResponse<VerificationChallenge>> CreateVerificationAsync(
        string cookie,
        DeviceFingerprint fingerprint,
        CancellationToken ct = default)
    {
        // Without captcha_version the server keeps answering with the legacy v3
        // gt/challenge payload; captcha_version=v4 returns captcha_id/offline/risk_type.
        const string query = "is_high=true&captcha_version=v4";
        var url = BbsBase + "/misc/api/createVerification?" + query;
        ApiResponse<VerificationChallenge>? last = null;
        foreach (var signQuery in new[] { true, false })
        {
            var headers = BuildApiHeaders(cookie, fingerprint, 2);
            headers["x-rpc-game_biz"] = "bbs_cn";
            headers["DS"] = MiHoYoSign.CreateDs(BbsSalt, null, signQuery ? query : null);
            var (status, body) = await SendGetAsync(url, headers, ct).ConfigureAwait(false);
            var response = ParseResponse<VerificationChallenge>(status, body);
            if (response.IsOk) return response;
            last = response;
        }
        return last ?? new ApiResponse<VerificationChallenge> { Retcode = -1, Message = "获取验证码失败" };
    }

    public async Task<ApiResponse<VerifyVerificationData>> VerifyVerificationAsync(
        string cookie,
        DeviceFingerprint fingerprint,
        CaptchaResult result,
        CancellationToken ct = default)
    {
        var fields = new Dictionary<string, string>();
        if (result.IsV4)
        {
            fields["lot_number"] = result.LotNumber;
            fields["captcha_output"] = result.CaptchaOutput;
            fields["pass_token"] = result.PassToken;
            fields["gen_time"] = result.GenTime;
            fields["captcha_version"] = "v4";
        }
        else
        {
            fields["geetest_challenge"] = result.Challenge;
            fields["geetest_validate"] = result.Validate;
            fields["geetest_seccode"] = result.Seccode;
        }
        var body = JsonSerializer.Serialize(fields);
        var headers = BuildApiHeaders(cookie, fingerprint, 2);
        headers["x-rpc-game_biz"] = "bbs_cn";
        headers["DS"] = MiHoYoSign.CreateDs(BbsSalt, body, "");
        var (status, text) = await SendPostAsync(BbsBase + "/misc/api/verifyVerification", headers, body, ct)
            .ConfigureAwait(false);
        return ParseResponse<VerifyVerificationData>(status, text);
    }

    private static Dictionary<string, string> BuildApiHeaders(
        string? cookie,
        DeviceFingerprint fp,
        int clientType,
        string? appVersion = null)
    {
        bool web = clientType == 5;
        var version = string.IsNullOrEmpty(appVersion) ? DeviceProfile.AppVersion : appVersion;
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json, text/plain, */*",
            ["User-Agent"] = web ? WebUa : AndroidUa,
            ["x-rpc-app_id"] = DeviceProfile.AppId,
            ["x-rpc-app_version"] = version,
            ["x-rpc-client_type"] = clientType.ToString(),
            ["x-rpc-language"] = "zh-cn",
            ["x-rpc-device_id"] = fp.DeviceId,
            ["x-rpc-device_fp"] = fp.Fp,
            ["x-rpc-device_name"] = DeviceProfile.DeviceName,
            ["x-rpc-device_model"] = DeviceProfile.DeviceModel,
            ["x-rpc-sys_version"] = DeviceProfile.SysVersion,
            ["x-rpc-channel"] = DeviceProfile.Channel,
            ["x-rpc-sdk_version"] = DeviceProfile.SdkVersion,
            ["x-rpc-account_version"] = DeviceProfile.SdkVersion,
        };
        if (!string.IsNullOrEmpty(cookie)) headers["Cookie"] = cookie;
        return headers;
    }

    private static Dictionary<string, string> BuildDailyNoteHeaders(
        string cookie,
        DeviceFingerprint fp,
        int clientType,
        string? appVersion = null)
    {
        bool web = clientType == 5;
        var headers = BuildApiHeaders(cookie, fp, clientType, appVersion);
        headers["x-rpc-signgame"] = "hk4e";
        if (web)
        {
            headers["x-rpc-verify_key"] = DeviceProfile.AppId;
            headers["x-rpc-page"] = "v7.2.2-gr-cn_#/ys/daily";
            headers["Origin"] = "https://webstatic.mihoyo.com";
            headers["Referer"] = "https://webstatic.mihoyo.com/app/community-game-records/index.html?v=6";
        }
        else
        {
            headers["Referer"] = "https://app.mihoyo.com";
        }
        return headers;
    }

    private static async Task<(int Status, string Body)> SendGetAsync(
        string url,
        Dictionary<string, string> headers,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        ApplyHeaders(request, headers);
        using var response = await HttpClientHolder.Client
            .SendAsync(request, HttpCompletionOption.ResponseContentRead, ct)
            .ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ((int)response.StatusCode, body);
    }

    private static async Task<(int Status, string Body)> SendPostAsync(
        string url,
        Dictionary<string, string> headers,
        string body,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        ApplyHeaders(request, headers);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await HttpClientHolder.Client
            .SendAsync(request, HttpCompletionOption.ResponseContentRead, ct)
            .ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ((int)response.StatusCode, text);
    }

    private static void ApplyHeaders(HttpRequestMessage request, Dictionary<string, string> headers)
    {
        foreach (var kv in headers)
        {
            if (string.Equals(kv.Key, "Content-Type", StringComparison.OrdinalIgnoreCase)) continue;
            request.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
        }
    }

    private static (int Code, string Message) ParseEnvelope(int status, string body)
    {
        if (body.TrimStart().StartsWith("<", StringComparison.Ordinal))
        {
            return (-2, status == 429 ? "请求过于频繁（触发风控）" : "触发风控验证（返回 HTML）");
        }
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            return (GetInt(root, "retcode", -1), GetString(root, "message"));
        }
        catch (Exception ex)
        {
            return (-1, "响应解析失败：" + ex.Message);
        }
    }

    private static ApiResponse<T> ParseResponse<T>(int status, string body)
    {
        if (body.TrimStart().StartsWith("<", StringComparison.Ordinal))
        {
            return new ApiResponse<T>
            {
                Retcode = -2,
                Message = status == 429 ? "请求过于频繁（触发风控）" : "触发风控验证（返回 HTML）",
            };
        }
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            int code = GetInt(root, "retcode", -1);
            string message = GetString(root, "message");
            T? data = default;
            if (code == 0 &&
                root.TryGetProperty("data", out var dataElement) &&
                dataElement.ValueKind != JsonValueKind.Null &&
                dataElement.ValueKind != JsonValueKind.Undefined)
            {
                data = dataElement.Deserialize<T>(JsonOptions);
            }
            return new ApiResponse<T> { Retcode = code, Message = message, Data = data };
        }
        catch (Exception ex)
        {
            return new ApiResponse<T> { Retcode = -1, Message = "响应解析失败：" + ex.Message };
        }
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
        return element.ValueKind == JsonValueKind.String ? element.GetString() ?? "" : "";
    }
}
