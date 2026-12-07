using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

internal sealed class TclError(string message) : Exception(message);
internal sealed record Login(string Email, string PasswordHash, string Region);
internal sealed record Unit(string Id, string Name, string ProductKey, bool Online, bool Supported,
    double? Indoor, double? Outdoor, int Min, int Max, Dictionary<string, int> State)
{
    internal int Get(string key) => State.GetValueOrDefault(key, -1);
    internal bool On => Get("powerSwitch") == 1;
}

internal sealed class Cloud(Login login, HttpClient? transport = null)
{
    internal static readonly Dictionary<string, string> Regions = new()
    {
        ["Pakistan / Singapore"] = "sg.account.tcl.com",
        ["Europe"] = "pa.account.tcl.com",
        ["United States"] = "us.account.tcl.com",
    };

    private const string AppId = "wx6e1af3fa84fbe523";
    private static readonly HttpClient Network = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(25),
    };
    private readonly HttpClient http = transport ?? Network;
    private string username = "", country = "", sso = "", access = "", region = "", cloud = "", device = "";
    private DateTimeOffset started;
    private Aws? aws;
    private sealed record Aws(string Key, string Secret, string Token, double Expires);

    internal static string PasswordHash(string password) => Hex(MD5.HashData(Utf8(password)));
    private static byte[] Utf8(string value) => Encoding.UTF8.GetBytes(value);
    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);
    private static string Sha(string value) => Hex(SHA256.HashData(Utf8(value)));
    private static byte[] Hmac(byte[] key, string value) => HMACSHA256.HashData(key, Utf8(value));

    internal async Task SignIn()
    {
        if (!Regions.TryGetValue(login.Region, out var host)) throw new TclError("Choose your TCL Home account region.");
        var auth = await Post($"https://{host}/account/login?clientId=54148614", new
        {
            equipment = 2, password = login.PasswordHash, osType = 1, username = login.Email,
            clientVersion = "4.8.1", osVersion = "6.0", deviceModel = "AndroidAndroid SDK built for x86", captchaRule = 2, channel = "app",
        }, new() { ["th_platform"] = "android", ["th_version"] = "4.8.1", ["th_appbulid"] = "830" });
        username = String(Prop(auth, "user"), "username");
        sso = String(auth, "token");
        if (Number(Prop(auth, "status")) != 1 || username.Length == 0 || sso.Length == 0)
            throw new TclError("TCL rejected sign-in. Check your TCL Home password and account region.");
        country = String(Prop(auth, "user"), "countryAbbr", "country_abbr");
        var endpoints = Prop(await Post("https://prod-center.aws.tcljd.com/v3/global/cloud_url_get",
            new { ssoId = username, ssoToken = sso }), "data");
        region = String(endpoints, "cloud_region");
        if (!Regex.IsMatch(region, @"\A[a-z]{2}-[a-z]+-[0-9]+\z")) throw new TclError("TCL returned an unsupported cloud region.");
        cloud = Trusted(String(endpoints, "cloud_url"));
        device = Trusted(String(endpoints, "device_url"));
        await Renew();
        started = DateTimeOffset.UtcNow;
    }

    private async Task Renew()
    {
        var result = Prop(await Post(cloud + "/v3/auth/refresh_tokens", new { userId = username, ssoToken = sso, appId = AppId }), "data");
        var token = String(result, "cognito_token", "cognitoToken");
        var accessToken = String(result, "saas_token", "saasToken");
        string identity;
        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3 || accessToken.Length == 0) throw new FormatException();
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            using var json = JsonDocument.Parse(Convert.FromBase64String(payload.PadRight((payload.Length + 3) / 4 * 4, '=')));
            identity = String(json.RootElement, "sub");
        }
        catch (Exception error) when (error is FormatException or JsonException)
        { throw new TclError("TCL returned an unreadable session token."); }
        if (identity.Length == 0) throw new TclError("TCL did not provide a device identity.");
        var data = Prop(await Post($"https://cognito-identity.{region}.amazonaws.com/", new
        {
            IdentityId = identity, Logins = new Dictionary<string, string> { ["cognito-identity.amazonaws.com"] = token },
        }, new()
        {
            ["x-amz-target"] = "AWSCognitoIdentityService.GetCredentialsForIdentity",
            ["content-type"] = "application/x-amz-json-1.1",
        }), "Credentials");
        var credentials = new Aws(String(data, "AccessKeyId"), String(data, "SecretKey"), String(data, "SessionToken"), Number(Prop(data, "Expiration")));
        if (credentials.Key.Length == 0 || credentials.Secret.Length == 0 || credentials.Token.Length == 0 || !double.IsFinite(credentials.Expires))
            throw new TclError("Could not obtain temporary TCL device credentials.");
        access = accessToken;
        aws = credentials;
    }

    private async Task EnsureSession()
    {
        var now = DateTimeOffset.UtcNow;
        if (now - started > TimeSpan.FromMinutes(45)) await SignIn();
        else if (aws is null || aws.Expires - now.ToUnixTimeSeconds() < 120) await Renew();
    }

    internal async Task<Unit[]> Devices()
    {
        await EnsureSession();
        var headers = SignedHeaders(Guid.NewGuid().ToString("N")[..16]);
        headers["platform"] = "android";
        headers["appversion"] = "5.4.1";
        headers["thomeversion"] = "4.8.1";
        var data = Prop(await Post(device + "/v3/user/get_things", new { }, headers), "data");
        if (data.ValueKind != JsonValueKind.Array) throw new TclError("TCL returned an unreadable device list.");
        var units = data.EnumerateArray().Select(item =>
        {
            var model = String(item, "device_name", "deviceName");
            var id = String(item, "device_id", "deviceId");
            var name = String(item, "nick_name", "nickName");
            return (model, category: String(item, "category"),
                unit: new Unit(id, name.Length == 0 ? model : name, String(item, "productKey", "product_key"),
                    Number(Prop(item, "is_online", "isOnline")) == 1, false, null, null, 16, 30, new()));
        })
        .Where(item => item.unit.Id.Length > 0 && (item.model.Contains("AC", StringComparison.OrdinalIgnoreCase) ||
            item.category.Contains("air", StringComparison.OrdinalIgnoreCase)))
        .DistinctBy(item => item.unit.Id);
        return await Task.WhenAll(units.Select(item => ReadUnit(item.unit, item.model)));
    }

    private async Task<Unit> ReadUnit(Unit unit, string? model = null)
    {
        try
        {
            var raw = Prop(Prop(await AwsRequest($"things/{Encode(unit.Id)}/shadow", HttpMethod.Get), "state"), "reported");
            var state = new Dictionary<string, int>();
            if (raw.ValueKind == JsonValueKind.Object)
            {
                foreach (var item in raw.EnumerateObject())
                {
                    var number = Number(item.Value);
                    if (number is >= 0 and <= 100 && number == Math.Truncate(number)) state[item.Name] = (int)number;
                }
            }
            var min = Limit(Number(Prop(raw, "lowerTemperatureLimit")), 10, 30, 16);
            var max = Limit(Number(Prop(raw, "upperTemperatureLimit")), 20, 35, 30);
            if (min > max) (min, max) = (16, 30);
            var outdoor = Temperature(Prop(raw, "externalUnitTemperature"));
            return unit with
            {
                State = state, Min = min, Max = max,
                Indoor = Temperature(Prop(raw, "currentTemperature")), Outdoor = outdoor is >= -40 and <= 80 ? outdoor : null,
                Supported = (model is null ? unit.Supported : Regex.IsMatch(model, @"\ASplit AC(?:-[0-9]+)?\z"))
                    && state.GetValueOrDefault("powerSwitch", -1) is 0 or 1,
            };
        }
        catch (TclError) { return unit with { Supported = false, State = new() }; }
    }

    internal async Task<(Unit Unit, bool Confirmed)> Control(Unit unit, string key, int value)
    {
        var wanted = AcControls.Desired(unit, key, value);
        await AwsRequest($"topics/%24aws/things/{Encode(unit.Id)}/shadow/update?qos=1", HttpMethod.Post, new
        {
            state = new { desired = wanted }, clientToken = "mobile_" + DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        });
        var reported = unit;
        foreach (var delay in new[] { 500, 1000, 1500, 2000, 3000 })
        {
            await Task.Delay(delay);
            reported = await ReadUnit(unit);
            if (reported.Supported && wanted.All(item => reported.Get(item.Key) == item.Value)) return (reported, true);
        }
        return (reported, false);
    }

    internal async Task<(DateOnly Date, double? Kwh)[]> Energy(Unit unit)
    {
        await EnsureSession();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var dates = Enumerable.Range(-6, 7).Select(today.AddDays).ToArray();
        var readings = new Dictionary<DateOnly, double>();
        var headers = SignedHeaders(Guid.NewGuid().ToString());
        TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var iana);
        foreach (var (key, value) in new Dictionary<string, string>
        {
            ["platform"] = "ios", ["appVersion"] = "7.4.5", ["thomeversion"] = "7.0.5",
            ["ssoToken"] = sso, ["appId"] = AppId, ["appPackageName"] = "com.tcl.tclhome", ["countryCode"] = country,
            ["timeZone"] = iana ?? TimeZoneInfo.Local.Id, ["deviceId"] = unit.Id, ["productKey"] = unit.ProductKey,
        }) headers[key] = value;
        var data = await Send(device + "/v1/ac/statistics/electricity/summary?timeType=2", HttpMethod.Get, null, headers);
        if (Number(Prop(data, "code")) != 0) throw new TclError("Electricity readings are unavailable for this AC.");
        foreach (var month in Items(Prop(Prop(data, "data"), "ecoDetails")))
        foreach (var item in Items(Prop(month, "dataList")))
        {
            if (!DateOnly.TryParseExact(String(item, "time"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
            var value = Number(Prop(item, "totalElectricity", "electricity"));
            if (double.IsFinite(value) && value >= 0) readings[date] = value;
        }
        return dates.Select(date => (date, readings.TryGetValue(date, out var kwh) ? (double?)kwh : null)).ToArray();
    }

    private Dictionary<string, string> SignedHeaders(string nonce)
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        return new() { ["accesstoken"] = access, ["accept-language"] = "en", ["timestamp"] = timestamp,
            ["nonce"] = nonce, ["sign"] = PasswordHash(timestamp + nonce + access) };
    }

    private Task<JsonElement> AwsRequest(string path, HttpMethod method, object? payload = null)
    {
        var credentials = aws ?? throw new TclError("Sign in to TCL Home first.");
        var host = $"data-ats.iot.{region}.amazonaws.com";
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var day = stamp[..8];
        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = host, ["x-amz-date"] = stamp, ["x-amz-security-token"] = credentials.Token,
        };
        var body = payload is null ? null : JsonSerializer.Serialize(payload);
        if (body is not null) headers["content-type"] = "application/json";
        var split = path.Split('?', 2);
        var canonicalPath = "/" + string.Join("/", split[0].Split('/').Select(Encode));
        var query = split.Length == 2 ? split[1] : "";
        var signed = string.Join(";", headers.Keys);
        var canonical = string.Join("\n", method.Method, canonicalPath, query,
            string.Concat(headers.Select(item => $"{item.Key}:{item.Value}\n")), signed, Sha(body ?? ""));
        var scope = $"{day}/{region}/iotdata/aws4_request";
        var key = Hmac(Hmac(Hmac(Hmac(Utf8("AWS4" + credentials.Secret), day), region), "iotdata"), "aws4_request");
        var signature = Hex(Hmac(key, $"AWS4-HMAC-SHA256\n{stamp}\n{scope}\n{Sha(canonical)}"));
        headers["authorization"] = $"AWS4-HMAC-SHA256 Credential={credentials.Key}/{scope}, SignedHeaders={signed}, Signature={signature}";
        return Send($"https://{host}/{path}", method, body, headers);
    }

    private Task<JsonElement> Post(string url, object payload, Dictionary<string, string>? headers = null)
    {
        headers ??= new();
        headers.TryAdd("content-type", "application/json; charset=UTF-8");
        headers["user-agent"] = "Android";
        return Send(url, HttpMethod.Post, JsonSerializer.Serialize(payload), headers);
    }

    private async Task<JsonElement> Send(string url, HttpMethod method, string? body, IEnumerable<KeyValuePair<string, string>> headers)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = new ByteArrayContent(Utf8(body));
        foreach (var (name, value) in headers)
        {
            if (name == "content-type") request.Content!.Headers.ContentType = MediaTypeHeaderValue.Parse(value);
            else request.Headers.TryAddWithoutValidation(name, value);
        }
        try
        {
            using var response = await http.SendAsync(request);
            if (!response.IsSuccessStatusCode) throw new TclError($"TCL’s cloud returned HTTP {(int)response.StatusCode}.");
            var data = await response.Content.ReadAsStringAsync();
            using var json = JsonDocument.Parse(data.Length == 0 ? "{}" : data);
            var code = Number(Prop(json.RootElement, "code"));
            if (double.IsFinite(code) && code is not (0 or 1 or 200)) throw new TclError($"TCL declined the request (code {code}).");
            return json.RootElement.Clone();
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        { throw new TclError("Could not reach TCL’s cloud. Check your internet connection and retry."); }
        catch (JsonException) { throw new TclError("TCL returned an unreadable response."); }
    }

    private static string Trusted(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var address) || address.Scheme != "https" || !address.IsDefaultPort ||
            address.UserInfo.Length != 0 || !address.Host.EndsWith(".tcljd.com", StringComparison.OrdinalIgnoreCase))
            throw new TclError("TCL returned an unsupported service address.");
        return address.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    private static JsonElement Prop(JsonElement item, params string[] names)
    {
        if (item.ValueKind == JsonValueKind.Object)
            foreach (var name in names)
                if (item.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null) return value;
        return default;
    }
    private static IEnumerable<JsonElement> Items(JsonElement item) => item.ValueKind == JsonValueKind.Array ? item.EnumerateArray() : [];
    private static string String(JsonElement item, params string[] names) => Prop(item, names) is { ValueKind: JsonValueKind.String } value ? value.GetString() ?? "" : "";
    private static double Number(JsonElement item) => item.ValueKind switch
    {
        JsonValueKind.Number when item.TryGetDouble(out var value) => value,
        JsonValueKind.String when double.TryParse(item.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) => value,
        JsonValueKind.True => 1,
        JsonValueKind.False => 0,
        _ => double.NaN,
    };
    private static double? Temperature(JsonElement item) => Number(item) is var value && double.IsFinite(value) && value != -1 ? value : null;
    private static int Limit(double value, int min, int max, int fallback) => value >= min && value <= max && value == Math.Truncate(value) ? (int)value : fallback;
    internal static string Encode(string value) => Uri.EscapeDataString(value);
}
