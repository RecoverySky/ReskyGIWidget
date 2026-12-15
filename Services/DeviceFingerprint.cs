using System.Buffers;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ReskyGIWidget.Services;

internal sealed class DeviceState
{
    public string Id { get; set; } = "";
    public string Fp { get; set; } = "";
    public string SeedId { get; set; } = "";
    public string SeedTime { get; set; } = "";
}

/// <summary>
/// Mirrors the device-fp flow of the miHoYo bbs app: a stable device id and
/// fingerprint are kept locally, a seed is issued once and persisted, and the
/// fingerprint is refreshed once per application start.
/// </summary>
public sealed class DeviceFingerprint
{
    private const string BaseUrl = "https://public-data-api.mihoyo.com";
    private readonly object _initLock = new();
    private readonly object _stateLock = new();
    private Task? _initTask;
    private DeviceState _state = new();

    public DeviceFingerprint()
    {
        Load();
    }

    public string DeviceId
    {
        get { lock (_stateLock) return _state.Id; }
    }

    public string Fp
    {
        get { lock (_stateLock) return _state.Fp; }
    }

    public Task EnsureInitializedAsync()
    {
        lock (_initLock)
        {
            _initTask ??= InitializeCoreAsync();
            return _initTask;
        }
    }

    private void Load()
    {
        try
        {
            if (File.Exists(AppPaths.DeviceFile))
            {
                var loaded = JsonSerializer.Deserialize<DeviceState>(File.ReadAllText(AppPaths.DeviceFile));
                if (loaded is not null) _state = loaded;
            }
        }
        catch
        {
            _state = new DeviceState();
        }

        bool changed = false;
        if (string.IsNullOrWhiteSpace(_state.Id) || !Guid.TryParse(_state.Id, out _))
        {
            _state.Id = DeviceIdentity.New();
            changed = true;
        }
        if (string.IsNullOrWhiteSpace(_state.Fp))
        {
            _state.Fp = GenerateDefaultFp();
            changed = true;
        }
        if (changed) Save();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            File.WriteAllText(AppPaths.DeviceFile, JsonSerializer.Serialize(_state, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
        }
    }

    private async Task InitializeCoreAsync()
    {
        try
        {
            await RefreshFingerprintAsync().ConfigureAwait(false);
        }
        catch
        {
            // keep the previously persisted fingerprint
        }
    }

    private async Task RefreshFingerprintAsync()
    {
        string deviceId;
        string fp;
        string seedId;
        string seedTime;
        lock (_stateLock)
        {
            deviceId = _state.Id;
            fp = _state.Fp;
            seedId = _state.SeedId;
            seedTime = _state.SeedTime;
        }

        // The app first asks which extension fields the server wants.
        try
        {
            using var listReq = new HttpRequestMessage(
                HttpMethod.Get,
                BaseUrl + "/device-fp/api/getExtList?platform=2&app_name=bbs_cn");
            listReq.Headers.TryAddWithoutValidation("Accept", "application/json");
            using var listResp = await HttpClientHolder.Client.SendAsync(listReq).ConfigureAwait(false);
            await listResp.Content.ReadAsStringAsync().ConfigureAwait(false);
        }
        catch
        {
        }

        if (string.IsNullOrWhiteSpace(seedId))
        {
            seedId = DeviceIdentity.New();
            seedTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
            lock (_stateLock)
            {
                _state.SeedId = seedId;
                _state.SeedTime = seedTime;
            }
            Save();
        }

        var payload = BuildFingerprintPayload(deviceId, seedId, seedTime, fp);
        string? serverFp = null;
        try
        {
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await HttpClientHolder.Client
                .PostAsync(BaseUrl + "/device-fp/api/getFp", content)
                .ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            serverFp = ParseServerFp(body);
        }
        catch
        {
        }

        lock (_stateLock)
        {
            if (!string.IsNullOrEmpty(serverFp) && serverFp.Length >= 8)
            {
                _state.Fp = serverFp;
            }
            else if (string.IsNullOrEmpty(_state.Fp) || _state.Fp.Length < 11)
            {
                // The app falls back to an 11-digit error fingerprint.
                _state.Fp = GenerateErrorFp();
            }
        }
        Save();
    }

    private static string BuildFingerprintPayload(string deviceId, string seedId, string seedTime, string fp)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("device_id", deviceId);
            writer.WriteString("seed_id", seedId);
            writer.WriteString("seed_time", seedTime);
            writer.WriteString("platform", "2");
            writer.WriteString("device_fp", fp);
            writer.WriteString("appname", "bbs_cn");
            writer.WriteString("ext_fields", JsonSerializer.Serialize(DeviceProfile.BuildExtFields(deviceId)));
            if (!string.IsNullOrEmpty(deviceId))
                writer.WriteString("bbs_device_id", deviceId);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static string? ParseServerFp(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("data", out var data)) return null;
            if (data.ValueKind == JsonValueKind.String)
            {
                var inner = data.GetString();
                if (string.IsNullOrWhiteSpace(inner)) return null;
                using var innerDoc = JsonDocument.Parse(inner);
                return ExtractFp(innerDoc.RootElement);
            }
            return ExtractFp(data);
        }
        catch
        {
            return null;
        }
    }

    private static string? ExtractFp(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        if (element.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number)
        {
            if (!code.TryGetInt32(out var value) || (value != 0 && value != 200)) return null;
        }
        if (element.TryGetProperty("device_fp", out var fp) && fp.ValueKind == JsonValueKind.String)
            return fp.GetString();
        return null;
    }

    private static string GenerateDefaultFp() => GenerateDigits(10);
    private static string GenerateErrorFp() => GenerateDigits(11);

    private static string GenerateDigits(int length)
    {
        var sb = new StringBuilder(length);
        sb.Append(Random.Shared.Next(1, 10));
        for (int i = 1; i < length; i++) sb.Append(Random.Shared.Next(0, 10));
        return sb.ToString();
    }
}
