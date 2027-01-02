using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LunarCookies.Core;

public sealed class RaveAltsException : Exception
{
    public RaveAltsException(string message, string? translationKey, params object[] args)
        : base(message)
    {
        ErrorType = null;
        HttpStatus = 0;
        TranslationKey = translationKey;
        Args = args ?? Array.Empty<object>();
    }

    public RaveAltsException(string message, Exception? cause, string? translationKey, params object[] args)
        : base(message, cause)
    {
        ErrorType = null;
        HttpStatus = 0;
        TranslationKey = translationKey;
        Args = args ?? Array.Empty<object>();
    }

    private RaveAltsException(string message, Exception? cause, string? errorType, int httpStatus,
        string? translationKey, object[] args)
        : base(message, cause)
    {
        ErrorType = errorType;
        HttpStatus = httpStatus;
        TranslationKey = translationKey;
        Args = args ?? Array.Empty<object>();
    }

    public static RaveAltsException ApiError(string message, string? errorType, int httpStatus,
        string? translationKey, params object[] args) =>
        new(message, null, errorType, httpStatus, translationKey, args ?? Array.Empty<object>());

    public string? ErrorType { get; }
    public int HttpStatus { get; }
    public string? TranslationKey { get; }
    public object[] Args { get; }
}

public sealed class RaveAltsStockItem
{
    public RaveAltsStockItem(string type, string displayName, int count)
    {
        Type = type ?? "";
        DisplayName = !string.IsNullOrEmpty(displayName) ? displayName : Type;
        Count = Math.Max(0, count);
    }

    public string Type { get; }
    public string DisplayName { get; }
    public int Count { get; }
}

public sealed class RaveAltsStock
{
    public RaveAltsStock(string status, IReadOnlyDictionary<string, int>? stock)
    {
        Status = status ?? "success";
        var copy = new Dictionary<string, int>(StringComparer.Ordinal);
        var items = new List<RaveAltsStockItem>();
        if (stock != null)
        {
            foreach (KeyValuePair<string, int> entry in stock)
            {
                if (string.IsNullOrWhiteSpace(entry.Key))
                    continue;
                int count = Math.Max(0, entry.Value);
                copy[entry.Key] = count;
                items.Add(new RaveAltsStockItem(entry.Key, RaveAltsClient.FormatAccountType(entry.Key), count));
            }
        }
        Stock = copy;
        Items = items;
    }

    public string Status { get; }
    public IReadOnlyDictionary<string, int> Stock { get; }
    public IReadOnlyList<RaveAltsStockItem> Items { get; }

    public int CountFor(string accountType) =>
        Stock.TryGetValue(accountType ?? "", out int count) ? count : 0;

    public int TotalCount()
    {
        int total = 0;
        foreach (int count in Stock.Values)
        {
            if (count > 0)
                total += count;
        }
        return total;
    }

    public int InStockTypeCount() => Stock.Values.Count(count => count > 0);
}

public sealed class RaveAltsKeyInfo
{
    public RaveAltsKeyInfo(string status, double availableCredits, double requiredCredits,
        string keyChecked, long timestamp)
    {
        Status = status ?? "success";
        AvailableCredits = availableCredits;
        RequiredCredits = requiredCredits;
        KeyMasked = RaveAltsClient.MaskApiKey(keyChecked);
        Timestamp = timestamp;
    }

    public string Status { get; }
    public double AvailableCredits { get; }
    public double RequiredCredits { get; }
    public string KeyMasked { get; }
    public long Timestamp { get; }

    public string FormattedCredits() => RaveAltsClient.FormatCredits(AvailableCredits);

    public override string ToString() =>
        $"RaveAltsKeyInfo[credits={FormattedCredits()}, key={KeyMasked}]";
}

public sealed class RaveAltsAccount
{
    public enum Format
    {
        EmailPass,
        EmailPassToken,
        Cookie,
        Raw
    }

    public RaveAltsAccount(Format format, string? email, string? password, string? authToken,
        string? cookie, string? filename, string? raw)
    {
        FormatKind = format;
        Email = email ?? "";
        Password = password ?? "";
        AuthToken = authToken ?? "";
        Cookie = cookie ?? "";
        Filename = filename ?? "";
        Raw = raw ?? "";
    }

    public Format FormatKind { get; }
    public string Email { get; }
    public string Password { get; }
    public string AuthToken { get; }
    public string Cookie { get; }
    public string Filename { get; }
    public string Raw { get; }

    // Alias matching the reference model's format() getter.
    public Format FormatValue => FormatKind;

    public string FormatName => FormatKind switch
    {
        Format.EmailPass => "email_pass",
        Format.EmailPassToken => "email_pass_token",
        Format.Cookie => "cookie",
        _ => "raw"
    };

    public bool HasEmail => !string.IsNullOrWhiteSpace(Email);

    public string? ImportPayload()
    {
        if (!string.IsNullOrWhiteSpace(Cookie))
            return Cookie.Trim();
        if (!string.IsNullOrWhiteSpace(AuthToken))
            return AuthToken.Trim();
        if (!string.IsNullOrWhiteSpace(Raw) && RaveAltsClient.LooksLikeImportablePayload(Raw))
            return RaveAltsClient.ExtractRawImportPayload(Raw);
        return null;
    }

    public bool IsImportable => ImportPayload() != null;

    public string CredentialLine()
    {
        if (FormatKind == Format.Cookie && !string.IsNullOrEmpty(Cookie))
            return Cookie;
        if (FormatKind == Format.EmailPassToken && !string.IsNullOrEmpty(Email))
            return Email + ":" + Password + ":" + AuthToken;
        if (FormatKind == Format.EmailPass && !string.IsNullOrEmpty(Email))
            return string.IsNullOrEmpty(Password) ? Email : Email + ":" + Password;
        if (!string.IsNullOrEmpty(Raw))
            return Raw;
        if (!string.IsNullOrEmpty(Cookie))
            return Cookie;
        if (!string.IsNullOrEmpty(AuthToken))
            return AuthToken;
        if (!string.IsNullOrEmpty(Email))
            return string.IsNullOrEmpty(Password) ? Email : Email + ":" + Password;
        return "";
    }

    /// <summary>
    /// Safe UI label that never includes passwords, cookies, or access/refresh tokens.
    /// Truncates at ':' so malformed credentials never leak.
    /// </summary>
    public string SafeLabel()
    {
        if (HasEmail)
        {
            string clean = StripAfterColon(Email.Trim());
            if (!string.IsNullOrEmpty(clean))
                return clean;
        }
        if (!string.IsNullOrWhiteSpace(Filename))
        {
            string clean = StripAfterColon(Filename.Trim());
            if (!string.IsNullOrEmpty(clean))
                return clean;
        }
        if (FormatKind == Format.Cookie)
            return "cookie";
        if (FormatKind == Format.EmailPassToken)
            return "token";
        return "account";
    }

    private static string StripAfterColon(string text)
    {
        int colon = text.IndexOf(':');
        return colon >= 0 ? text[..colon].Trim() : text;
    }

    public override string ToString() =>
        "RaveAltsAccount[format=" + FormatName + ", label=" + SafeLabel() + ", importable=" + IsImportable + "]";
}

public sealed class RaveAltsPurchaseResult
{
    public RaveAltsPurchaseResult(string? status, string? orderId, string? accountType, int amount,
        double creditsRemoved, double refunded, IReadOnlyList<RaveAltsAccount>? accounts)
    {
        Status = status ?? "success";
        OrderId = orderId ?? "";
        AccountType = accountType ?? "";
        Amount = Math.Max(0, amount);
        CreditsRemoved = creditsRemoved;
        Refunded = refunded;
        Accounts = accounts ?? Array.Empty<RaveAltsAccount>();
    }

    public string Status { get; }
    public string OrderId { get; }
    public string AccountType { get; }
    public int Amount { get; }
    public double CreditsRemoved { get; }
    public double Refunded { get; }
    public IReadOnlyList<RaveAltsAccount> Accounts { get; }

    public bool IsSuccess => "success".Equals(Status, StringComparison.OrdinalIgnoreCase);
    public bool IsValidating => "validating".Equals(Status, StringComparison.OrdinalIgnoreCase);
    public bool IsRefunded => "refunded".Equals(Status, StringComparison.OrdinalIgnoreCase);
    public bool HasPartialRefund => !IsRefunded && Refunded > 0.0;

    public List<string> ImportablePayloads() => RaveAltsClient.ExtractImportablePayloads(Accounts);
    public List<string> Emails() => RaveAltsClient.ExtractEmails(Accounts);
}

public sealed class RaveAltsHistoryEntry
{
    public RaveAltsHistoryEntry(string? orderId, string? accountType, string? status, int amount,
        double creditsRemoved, double refunded, long timestamp, string? timestampText,
        IReadOnlyList<RaveAltsAccount>? accounts)
    {
        OrderId = orderId ?? "";
        AccountType = accountType ?? "";
        Status = status ?? "";
        Amount = Math.Max(0, amount);
        CreditsRemoved = creditsRemoved;
        Refunded = refunded;
        Timestamp = timestamp;
        TimestampText = timestampText ?? "";
        Accounts = accounts ?? Array.Empty<RaveAltsAccount>();
    }

    public string OrderId { get; }
    public string AccountType { get; }
    public string Status { get; }
    public int Amount { get; }
    public double CreditsRemoved { get; }
    public double Refunded { get; }
    public long Timestamp { get; }
    public string TimestampText { get; }
    public IReadOnlyList<RaveAltsAccount> Accounts { get; }

    public bool IsValidating => "validating".Equals(Status, StringComparison.OrdinalIgnoreCase)
        || "pending".Equals(Status, StringComparison.OrdinalIgnoreCase);

    public bool IsRefunded => "refunded".Equals(Status, StringComparison.OrdinalIgnoreCase);

    public bool HasPartialRefund => !IsRefunded && Refunded > 0.0;

    public List<string> ImportablePayloads() =>
        IsRefunded ? new List<string>() : RaveAltsClient.ExtractImportablePayloads(Accounts);

    public List<string> Emails() => RaveAltsClient.ExtractEmails(Accounts);

    public List<string> CredentialLines() => RaveAltsClient.ExtractCredentialLines(Accounts);
}

public sealed class RaveAltsAccountData
{
    public RaveAltsAccountData(string? status, string? email,
        IReadOnlyDictionary<string, string>? fields, string? rawJson)
    {
        Status = status ?? "success";
        Email = email ?? "";
        Fields = fields ?? new Dictionary<string, string>();
        RawJson = rawJson ?? "{}";
    }

    public string Status { get; }
    public string Email { get; }
    public IReadOnlyDictionary<string, string> Fields { get; }
    public string RawJson { get; }
}

/// <summary>
/// Client for the RaveAlts public Alts REST API (https://ravealts.com/alts).
/// Supports public stock, key info, purchases, cached account data and history.
/// </summary>
public sealed class RaveAltsClient : IDisposable
{
    public const string DefaultBaseUrl = "https://ravealts.com/alts";
    public const string SettingsUrl = "https://ravealts.com/settings";
    public const string StoreUrl = "https://ravealts.com/dashboard/store";
    public const string DocsUrl = "https://ravealts.com/docs";
    public const int TimeoutMs = ProviderHttp.TimeoutMs;
    public const int PurchaseReadTimeoutMs = 60000;
    public const int MaxPurchaseAmount = 10;
    public const int DefaultHistoryLimit = 20;
    public const string UserAgent = ProviderHttp.UserAgent;

    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _apiKey;
    private readonly string _baseUrl;
    private readonly HttpClient _http;
    private bool _disposed;

    public RaveAltsClient(string? apiKey) : this(apiKey, DefaultBaseUrl, null) {}

    public RaveAltsClient(string? apiKey, string? baseUrl, HttpMessageHandler? handler = null)
    {
        _apiKey = apiKey?.Trim() ?? "";
        _baseUrl = ProviderHttp.NormalizeBaseUrl(baseUrl, DefaultBaseUrl);
        _http = new HttpClient(handler ?? CreateDefaultHandler(), disposeHandler: handler == null)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
        _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
    }

    private static HttpClientHandler CreateDefaultHandler() => new()
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    };

    public string ApiKey => _apiKey;
    public string BaseUrl => _baseUrl;

    public void RequireApiKey()
    {
        if (_apiKey.Length == 0)
        {
            throw RaveAltsException.ApiError("RaveAlts API key is required for this action.", "invalid_api_key", 401,
                "ias.error.ravealts.missingKey");
        }
    }

    public async Task<RaveAltsStock> GetStockAsync(CancellationToken ct = default)
    {
        JsonElement elem = await SendJsonAsync("GET", _baseUrl + "/stock", null, false,
            TimeoutMs, "GET /alts/stock", ct).ConfigureAwait(false);
        try
        {
            if (elem.ValueKind != JsonValueKind.Object)
                throw new JsonException("Expected JSON object from /stock");
            return ParseStock(elem);
        }
        catch (RaveAltsException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not RaveAltsException and not OperationCanceledException)
        {
            throw BuildParseException("stock", ex);
        }
    }

    public async Task<RaveAltsKeyInfo> GetKeyInfoAsync(CancellationToken ct = default)
    {
        RequireApiKey();
        JsonElement elem = await SendJsonAsync("GET", _baseUrl + "/key-info", null, true,
            TimeoutMs, "GET /alts/key-info", ct).ConfigureAwait(false);
        try
        {
            if (elem.ValueKind != JsonValueKind.Object)
                throw new JsonException("Expected JSON object from /key-info");
            return ParseKeyInfo(elem);
        }
        catch (RaveAltsException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw BuildParseException("key info", ex);
        }
    }

    public async Task<RaveAltsPurchaseResult> PurchaseAsync(string accountType, int amount, CancellationToken ct = default)
    {
        RequireApiKey();
        string trimmedType = accountType?.Trim() ?? "";
        if (trimmedType.Length == 0)
            throw new ArgumentException("Account type must not be empty.", nameof(accountType));
        if (amount < 1 || amount > MaxPurchaseAmount)
            throw new ArgumentOutOfRangeException(nameof(amount),
                "Amount must be between 1 and " + MaxPurchaseAmount + ": " + amount);

        var payload = new JsonObject
        {
            ["user_request"] = new JsonObject
            {
                ["account_type"] = trimmedType,
                ["amount"] = amount
            }
        };
        byte[] body = Encoding.UTF8.GetBytes(payload.ToJsonString());
        JsonElement elem = await SendJsonAsync("POST", _baseUrl + "/purchase", body, true,
            PurchaseReadTimeoutMs, "POST /alts/purchase", ct).ConfigureAwait(false);
        try
        {
            if (elem.ValueKind != JsonValueKind.Object)
                throw new JsonException("Expected JSON object from /purchase");
            return ParsePurchaseResult(elem);
        }
        catch (RaveAltsException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw BuildParseException("purchase result", ex);
        }
    }

    public async Task<RaveAltsAccountData> GetAccountDataAsync(string email, CancellationToken ct = default)
    {
        RequireApiKey();
        string trimmedEmail = email?.Trim() ?? "";
        if (trimmedEmail.Length == 0)
            throw new ArgumentException("Email must not be empty.", nameof(email));

        byte[] body = Encoding.UTF8.GetBytes(new JsonObject { ["email"] = trimmedEmail }.ToJsonString());
        JsonElement elem = await SendJsonAsync("POST", _baseUrl + "/purchase/get-account-data", body, true,
            TimeoutMs, "POST /alts/purchase/get-account-data", ct).ConfigureAwait(false);
        try
        {
            if (elem.ValueKind != JsonValueKind.Object)
                throw new JsonException("Expected JSON object from /purchase/get-account-data");
            return ParseAccountData(trimmedEmail, elem);
        }
        catch (RaveAltsException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw BuildParseException("account data", ex);
        }
    }

    public Task<List<RaveAltsHistoryEntry>> GetHistoryAsync(CancellationToken ct = default) =>
        GetHistoryAsync(DefaultHistoryLimit, ct);

    public async Task<List<RaveAltsHistoryEntry>> GetHistoryAsync(int limit, CancellationToken ct = default)
    {
        RequireApiKey();
        int safeLimit = Math.Max(1, Math.Min(100, limit));
        JsonElement elem = await SendJsonAsync("GET",
            _baseUrl + "/history?limit=" + safeLimit.ToString(CultureInfo.InvariantCulture), null, true,
            TimeoutMs, "GET /alts/history", ct).ConfigureAwait(false);
        try
        {
            return ParseHistory(elem);
        }
        catch (RaveAltsException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw BuildParseException("history", ex);
        }
    }

    private async Task<JsonElement> SendJsonAsync(string method, string url, byte[]? body, bool sendAuth,
        int readTimeoutMs, string operation, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(new HttpMethod(method), url);
            if (sendAuth && _apiKey.Length > 0)
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _apiKey);
            if (body != null)
            {
                var content = new ByteArrayContent(body);
                content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=UTF-8");
                req.Content = content;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(readTimeoutMs);
            using HttpResponseMessage resp = await _http.SendAsync(req, timeout.Token).ConfigureAwait(false);
            int code = (int)resp.StatusCode;
            if (code < 200 || code >= 300)
                await HandleHttpErrorAsync(resp, code, timeout.Token).ConfigureAwait(false);

            string respBody = await resp.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(respBody))
                throw new JsonException("Received empty response body from " + operation);

            using JsonDocument doc = JsonDocument.Parse(respBody);
            JsonElement parsed = doc.RootElement.Clone();
            if (parsed.ValueKind == JsonValueKind.Object)
                CheckBodyError(parsed, code);
            return parsed;
        }
        catch (RaveAltsException ex)
        {
            throw ScrubException(ex);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw BuildNetworkException("RaveAlts request timed out.", ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            string rawMsg = ex.Message ?? "";
            bool containsSecret = ContainsSensitiveData(ex.ToString());
            string safeMsg = ScrubText(rawMsg);
            throw new RaveAltsException("RaveAlts request failed: " + safeMsg, containsSecret ? null : ex,
                "ias.error.ravealts.network", safeMsg);
        }
    }

    private RaveAltsException BuildParseException(string operation, Exception ex)
    {
        string safeMsg = $"Invalid RaveAlts response for {operation}.";
        return new RaveAltsException(safeMsg, ContainsSensitiveData(ex.ToString()) ? null : ex,
            "ias.error.ravealts.failed", safeMsg);
    }

    private RaveAltsException BuildNetworkException(string message, Exception? cause)
    {
        string safeMsg = ScrubText(message);
        bool dropCause = cause != null && ContainsSensitiveData(cause.ToString());
        return new RaveAltsException("RaveAlts request failed: " + safeMsg, dropCause ? null : cause,
            "ias.error.ravealts.network", safeMsg);
    }

    private bool ContainsSensitiveData(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return false;
        if (_apiKey.Length > 0 && text.Contains(_apiKey, StringComparison.Ordinal))
            return true;
        return IsSensitiveValue(text)
            || text.Contains("__Host-MSAAUTH", StringComparison.Ordinal)
            || text.Contains("M.C", StringComparison.Ordinal)
            || text.Contains("eyJ", StringComparison.Ordinal);
    }

    private RaveAltsException ScrubException(RaveAltsException ex)
    {
        string message = ex.Message ?? "";
        bool needsScrub = ContainsSensitiveData(message)
            || (ex.InnerException != null && ContainsSensitiveData(ex.InnerException.ToString()));
        object[] args = ex.Args;
        if (!needsScrub && args.Length > 0)
        {
            foreach (object arg in args)
            {
                if (arg is string text && ContainsSensitiveData(text))
                {
                    needsScrub = true;
                    break;
                }
            }
        }
        if (!needsScrub)
            return ex;
        var cleanArgs = new object[args.Length];
        for (int i = 0; i < cleanArgs.Length; i++)
            cleanArgs[i] = args[i] is string text ? ScrubText(text) : args[i];
        return RaveAltsException.ApiError(ScrubText(message), ex.ErrorType, ex.HttpStatus,
            ex.TranslationKey, cleanArgs);
    }

    private string ScrubText(string? text)
    {
        if (text == null)
            return "";
        string cleaned = _apiKey.Length == 0 ? text : text.Replace(_apiKey, "[redacted]");
        if (IsSensitiveValue(cleaned) || cleaned.Contains("__Host-MSAAUTH", StringComparison.Ordinal))
            return "[redacted]";
        cleaned = Regex.Replace(cleaned, @"(?:Bearer|MCToken)\s+\S+", "[redacted]", RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(cleaned, @"\beyJ[A-Za-z0-9_-]*\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\b", "[redacted]");
        cleaned = Regex.Replace(cleaned, @"\bM\.C[^\s""',;}\]]+", "[redacted]");
        return cleaned.Length > 300 ? cleaned[..300] + "..." : cleaned;
    }

    private async Task HandleHttpErrorAsync(HttpResponseMessage resp, int code, CancellationToken ct)
    {
        string errText = "";
        try
        {
            errText = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            // Fall through to status mapping.
        }
        if (!string.IsNullOrWhiteSpace(errText))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(errText);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    JsonElement obj = doc.RootElement;
                    string? errorType = ProviderHttp.OptString(obj, "error_type", null);
                    string? message = ProviderHttp.OptString(obj, "message",
                        ProviderHttp.OptString(obj, "error", null));
                    if (errorType != null || message != null)
                        throw MapError(errorType, message, code);
                }
            }
            catch (RaveAltsException)
            {
                throw;
            }
            catch
            {
                // Non-JSON error body.
            }
        }
        throw MapError(null, null, code);
    }

    /// <summary>
    /// Checks for RaveAlts error payloads returned with HTTP 200 (the default behavior on /alts).
    /// </summary>
    public static void CheckBodyError(JsonElement obj, int httpStatus)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            return;
        string status = ProviderHttp.OptString(obj, "status", "") ?? "";
        if ("error".Equals(status, StringComparison.OrdinalIgnoreCase))
        {
            string? errorType = ProviderHttp.OptString(obj, "error_type", null);
            string? message = ProviderHttp.OptString(obj, "message",
                ProviderHttp.OptString(obj, "error", "Request failed"));
            throw MapError(errorType, message, httpStatus);
        }
        if (obj.TryGetProperty("success", out JsonElement success)
            && success.ValueKind == JsonValueKind.False)
        {
            string? errorType = ProviderHttp.OptString(obj, "error_type", null);
            string? message = ProviderHttp.OptString(obj, "message",
                ProviderHttp.OptString(obj, "error", "Request failed"));
            throw MapError(errorType, message, httpStatus);
        }
        bool knownNonErrorStatus = "success".Equals(status, StringComparison.OrdinalIgnoreCase)
            || "validating".Equals(status, StringComparison.OrdinalIgnoreCase)
            || "refunded".Equals(status, StringComparison.OrdinalIgnoreCase);
        if (!knownNonErrorStatus)
        {
            string? errorType = ProviderHttp.OptString(obj, "error_type", null);
            string? errorMsg = ProviderHttp.OptString(obj, "error", null);
            if (!string.IsNullOrWhiteSpace(errorType) || !string.IsNullOrWhiteSpace(errorMsg))
            {
                string? message = ProviderHttp.OptString(obj, "message", errorMsg);
                throw MapError(errorType, message, httpStatus);
            }
        }
    }

    /// <summary>
    /// Maps a RaveAlts error_type and/or HTTP status code to a localized exception.
    /// </summary>
    public static RaveAltsException MapError(string? errorType, string? message, int httpStatus)
    {
        string normalizedType = errorType?.Trim().ToLowerInvariant() ?? "";
        string? detail = !string.IsNullOrWhiteSpace(message) ? message.Trim() : null;

        if (normalizedType == "invalid_api_key" || httpStatus == 401)
        {
            return RaveAltsException.ApiError(detail ?? "Invalid API key", "invalid_api_key",
                httpStatus > 0 ? httpStatus : 401, "ias.error.ravealts.invalidKey");
        }
        if (normalizedType == "rate_limited" || httpStatus == 429)
        {
            return RaveAltsException.ApiError(detail ?? "Too many requests", "rate_limited",
                httpStatus > 0 ? httpStatus : 429, "ias.error.ravealts.rateLimited");
        }
        if (normalizedType == "insufficient_balance" || httpStatus == 402)
        {
            return RaveAltsException.ApiError(detail ?? "Insufficient balance", "insufficient_balance",
                httpStatus > 0 ? httpStatus : 402, "ias.error.ravealts.insufficientBalance");
        }
        if (normalizedType == "out_of_stock" || httpStatus == 409)
        {
            return RaveAltsException.ApiError(detail ?? "Out of stock", "out_of_stock",
                httpStatus > 0 ? httpStatus : 409, "ias.error.ravealts.outOfStock");
        }
        if (normalizedType == "not_found" || httpStatus == 404)
        {
            return RaveAltsException.ApiError(detail ?? "Resource not found", "not_found",
                httpStatus > 0 ? httpStatus : 404, "ias.error.ravealts.notFound");
        }
        if (normalizedType == "invalid_input" || httpStatus == 400)
        {
            return RaveAltsException.ApiError(detail ?? "Invalid input", "invalid_input",
                httpStatus > 0 ? httpStatus : 400, "ias.error.ravealts.invalidInput",
                detail ?? "Invalid parameters");
        }
        if (normalizedType == "internal_error" || httpStatus >= 500)
        {
            return RaveAltsException.ApiError(detail ?? "Internal server error", "internal_error",
                httpStatus > 0 ? httpStatus : 500, "ias.error.ravealts.internalError");
        }
        if (detail != null)
        {
            return RaveAltsException.ApiError(detail, normalizedType.Length == 0 ? null : normalizedType,
                httpStatus, "ias.error.ravealts.failed", detail);
        }
        return RaveAltsException.ApiError("RaveAlts returned HTTP " + httpStatus,
            null, httpStatus, "ias.error.ravealts.http", httpStatus);
    }

    public static RaveAltsStock ParseStock(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            return new RaveAltsStock("success", new Dictionary<string, int>());
        CheckBodyError(obj, 200);
        string status = ProviderHttp.OptString(obj, "status", "success") ?? "success";
        var stockMap = new Dictionary<string, int>(StringComparer.Ordinal);
        if (obj.TryGetProperty("stock", out JsonElement stockObj)
            && stockObj.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty entry in stockObj.EnumerateObject())
            {
                if (ProviderHttp.TryReadInt(entry.Value, out int count))
                    stockMap[entry.Name] = count;
            }
        }
        return new RaveAltsStock(status, stockMap);
    }

    public static RaveAltsKeyInfo ParseKeyInfo(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            return new RaveAltsKeyInfo("success", 0.0, 0.0, "", 0L);
        CheckBodyError(obj, 200);
        string status = ProviderHttp.OptString(obj, "status", "success") ?? "success";
        double available = ProviderHttp.OptDouble(obj, "available_credits",
            ProviderHttp.OptDouble(obj, "credits", 0.0));
        double required = ProviderHttp.OptDouble(obj, "required_credits", 0.0);
        string keyChecked = "";
        long timestamp = 0L;
        if (obj.TryGetProperty("request_summary", out JsonElement summary)
            && summary.ValueKind == JsonValueKind.Object)
        {
            keyChecked = ProviderHttp.OptString(summary, "key_checked", "") ?? "";
            timestamp = ProviderHttp.OptLong(summary, "timestamp", 0L);
        }
        return new RaveAltsKeyInfo(status, available, required, keyChecked, timestamp);
    }

    public static RaveAltsPurchaseResult ParsePurchaseResult(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            return new RaveAltsPurchaseResult("success", "", "", 0, 0.0, 0.0,
                Array.Empty<RaveAltsAccount>());
        CheckBodyError(obj, 200);
        string status = ProviderHttp.OptString(obj, "status", "success") ?? "success";
        string orderId = (ProviderHttp.OptString(obj, "order_id",
            ProviderHttp.OptString(obj, "orderId", "")) ?? "").Trim();
        string accountType = (ProviderHttp.OptString(obj, "account_type",
            ProviderHttp.OptString(obj, "accountType", "")) ?? "").Trim();
        int amount = ProviderHttp.OptInt(obj, "amount", 0);
        double creditsRemoved = ProviderHttp.OptDouble(obj, "credits_removed", 0.0);
        double refunded = ProviderHttp.OptDouble(obj, "refunded", 0.0);

        if (obj.TryGetProperty("request_summary", out JsonElement summary)
            && summary.ValueKind == JsonValueKind.Object)
        {
            string summaryOrderId = ProviderHttp.OptString(summary, "order_id",
                ProviderHttp.OptString(summary, "orderId", "")) ?? "";
            if (!string.IsNullOrWhiteSpace(summaryOrderId))
                orderId = summaryOrderId.Trim();
            string summaryType = ProviderHttp.OptString(summary, "account_type",
                ProviderHttp.OptString(summary, "accountType", "")) ?? "";
            if (!string.IsNullOrWhiteSpace(summaryType))
                accountType = summaryType.Trim();
            amount = ProviderHttp.OptInt(summary, "amount", amount);
            creditsRemoved = ProviderHttp.OptDouble(summary, "credits_removed", creditsRemoved);
            refunded = ProviderHttp.OptDouble(summary, "refunded", refunded);
        }

        List<RaveAltsAccount> accounts = ParseAccountsField(obj);
        if (amount == 0 && accounts.Count > 0)
            amount = accounts.Count;
        return new RaveAltsPurchaseResult(status, orderId, accountType, amount,
            creditsRemoved, refunded, accounts);
    }

    public static RaveAltsAccountData ParseAccountData(string? email, JsonElement obj)
    {
        string safeEmail = email ?? "";
        if (obj.ValueKind != JsonValueKind.Object)
            return new RaveAltsAccountData("success", safeEmail, new Dictionary<string, string>(), "{}");
        CheckBodyError(obj, 200);
        string status = ProviderHttp.OptString(obj, "status", "success") ?? "success";
        JsonElement dataElem = obj;
        if (obj.TryGetProperty("data", out JsonElement data))
            dataElem = data;

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        string rawJson = "{}";
        if (dataElem.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            JsonNode? redacted = RedactElement(dataElem, 0);
            rawJson = redacted != null ? redacted.ToJsonString(PrettyJsonOptions) : "{}";
            using JsonDocument doc = JsonDocument.Parse(rawJson);
            FlattenJson("", doc.RootElement, fields, 0);
        }
        return new RaveAltsAccountData(status, safeEmail, fields, rawJson);
    }

    public static List<RaveAltsHistoryEntry> ParseHistory(JsonElement root)
    {
        var entries = new List<RaveAltsHistoryEntry>();
        if (root.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return entries;
        JsonElement array = default;
        bool hasArray = false;
        if (root.ValueKind == JsonValueKind.Array)
        {
            array = root;
            hasArray = true;
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            CheckBodyError(root, 200);
            foreach (string key in new[] { "history", "purchases", "orders", "data", "results", "items" })
            {
                if (root.TryGetProperty(key, out JsonElement candidate)
                    && candidate.ValueKind == JsonValueKind.Array)
                {
                    array = candidate;
                    hasArray = true;
                    break;
                }
            }
        }
        if (!hasArray)
            return entries;

        foreach (JsonElement elem in array.EnumerateArray())
        {
            if (elem.ValueKind != JsonValueKind.Object)
                continue;
            JsonElement item = elem;
            JsonElement summary = default;
            bool hasSummary = item.TryGetProperty("request_summary", out summary)
                && summary.ValueKind == JsonValueKind.Object;
            JsonElement? summaryRef = hasSummary ? summary : null;

            string orderId = FirstString(item, summaryRef, "order_id", "orderId", "id");
            string accountType = FirstString(item, summaryRef, "account_type", "accountType", "product", "type");
            string status = FirstString(item, summaryRef, "status", "state");
            if (status.Length == 0)
                status = "success";

            int amount = ProviderHttp.OptInt(item, "amount",
                ProviderHttp.OptInt(item, "quantity", ProviderHttp.OptInt(item, "count", 0)));
            if (amount == 0 && summaryRef is { } sum1)
                amount = ProviderHttp.OptInt(sum1, "amount", 0);

            double creditsRemoved = ProviderHttp.OptDouble(item, "credits_removed",
                ProviderHttp.OptDouble(item, "creditsRemoved",
                    ProviderHttp.OptDouble(item, "cost",
                        ProviderHttp.OptDouble(item, "credits",
                            ProviderHttp.OptDouble(item, "price", 0.0)))));
            if (creditsRemoved == 0.0 && summaryRef is { } sum2)
                creditsRemoved = ProviderHttp.OptDouble(sum2, "credits_removed", 0.0);

            double refunded = ProviderHttp.OptDouble(item, "refunded",
                ProviderHttp.OptDouble(item, "refunded_credits",
                    ProviderHttp.OptDouble(item, "credits_refunded", 0.0)));
            if (refunded == 0.0 && summaryRef is { } sum3)
                refunded = ProviderHttp.OptDouble(sum3, "refunded", 0.0);

            long timestamp = ProviderHttp.OptLong(item, "timestamp", 0L);
            if (timestamp == 0L && summaryRef is { } sum4)
                timestamp = ProviderHttp.OptLong(sum4, "timestamp", 0L);
            string timestampText = FirstString(item, summaryRef, "created_at", "createdAt", "date", "timestamp");

            List<RaveAltsAccount> accounts = ParseAccountsField(item);
            if (amount == 0 && accounts.Count > 0)
                amount = accounts.Count;

            entries.Add(new RaveAltsHistoryEntry(orderId, accountType, status, amount,
                creditsRemoved, refunded, timestamp, timestampText, accounts));
        }
        return entries;
    }

    public static List<RaveAltsAccount> ParseAccounts(JsonElement array)
    {
        var result = new List<RaveAltsAccount>();
        if (array.ValueKind != JsonValueKind.Array)
            return result;
        foreach (JsonElement elem in array.EnumerateArray())
        {
            if (elem.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                continue;
            if (elem.ValueKind != JsonValueKind.Object)
            {
                if (elem.ValueKind == JsonValueKind.String)
                {
                    string rawValue = elem.GetString() ?? "";
                    if (!string.IsNullOrWhiteSpace(rawValue))
                        result.Add(new RaveAltsAccount(RaveAltsAccount.Format.Raw, "", "", "", "", "", rawValue));
                    continue;
                }
                if (elem.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                {
                    string rawValue = elem.GetRawText();
                    if (!string.IsNullOrWhiteSpace(rawValue))
                        result.Add(new RaveAltsAccount(RaveAltsAccount.Format.Raw, "", "", "", "", "", rawValue));
                }
                continue;
            }

            JsonElement a = elem;
            string cookie = ProviderHttp.OptString(a, "cookie", "") ?? "";
            string filename = ProviderHttp.OptString(a, "filename", "") ?? "";
            string email = ProviderHttp.OptString(a, "email", "") ?? "";
            string password = ProviderHttp.OptString(a, "password", "") ?? "";
            string authToken = ProviderHttp.OptString(a, "auth_token",
                ProviderHttp.OptString(a, "authToken", ProviderHttp.OptString(a, "token", ""))) ?? "";
            string raw = ProviderHttp.OptString(a, "raw", "") ?? "";

            RaveAltsAccount.Format format;
            if (!string.IsNullOrWhiteSpace(cookie))
                format = RaveAltsAccount.Format.Cookie;
            else if (!string.IsNullOrWhiteSpace(authToken))
                format = RaveAltsAccount.Format.EmailPassToken;
            else if (!string.IsNullOrWhiteSpace(email) || !string.IsNullOrWhiteSpace(password))
                format = RaveAltsAccount.Format.EmailPass;
            else
                format = RaveAltsAccount.Format.Raw;
            result.Add(new RaveAltsAccount(format, email, password, authToken, cookie, filename, raw));
        }
        return result;
    }

    private static List<RaveAltsAccount> ParseAccountsField(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            return new List<RaveAltsAccount>();
        foreach (string key in new[] { "accounts", "items", "delivered" })
        {
            if (obj.TryGetProperty(key, out JsonElement array) && array.ValueKind == JsonValueKind.Array)
                return ParseAccounts(array);
        }
        return new List<RaveAltsAccount>();
    }

    public static List<string> ExtractImportablePayloads(IReadOnlyList<RaveAltsAccount>? accounts)
    {
        var payloads = new List<string>();
        if (accounts == null)
            return payloads;
        foreach (RaveAltsAccount account in accounts)
        {
            if (account == null)
                continue;
            string? payload = account.ImportPayload();
            if (!string.IsNullOrEmpty(payload))
                payloads.Add(payload);
        }
        return payloads;
    }

    public static List<string> ExtractCredentialLines(IReadOnlyList<RaveAltsAccount>? accounts)
    {
        var lines = new List<string>();
        if (accounts == null)
            return lines;
        foreach (RaveAltsAccount account in accounts)
        {
            if (account == null)
                continue;
            string line = account.CredentialLine();
            if (!string.IsNullOrWhiteSpace(line))
                lines.Add(line);
        }
        return lines;
    }

    public static List<string> ExtractEmails(IReadOnlyList<RaveAltsAccount>? accounts)
    {
        var emails = new List<string>();
        if (accounts == null)
            return emails;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (RaveAltsAccount account in accounts)
        {
            if (account != null && account.HasEmail)
            {
                string email = account.Email.Trim();
                if (seen.Add(email))
                    emails.Add(email);
            }
        }
        return emails;
    }

    public static bool LooksLikeImportablePayload(string? text)
    {
        if (text == null)
            return false;
        string trimmed = text.Trim();
        if (trimmed.Length == 0)
            return false;
        if (trimmed.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[7..].Trim();
        else if (trimmed.StartsWith("MCToken ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[8..].Trim();
        if (trimmed.Contains("__Host-MSAAUTHP", StringComparison.Ordinal)
            || trimmed.Contains("__Host-MSAAUTH", StringComparison.Ordinal))
            return true;
        if (trimmed.Contains('\t')
            && (trimmed.Contains("login.live.com", StringComparison.Ordinal)
                || trimmed.Contains(".live.com", StringComparison.Ordinal)))
            return true;
        if (trimmed.Contains("\"mcToken\"", StringComparison.Ordinal))
            return true;
        if (!trimmed.Contains('\n'))
        {
            int lastColon = trimmed.LastIndexOf(':');
            if (lastColon > 0 && lastColon < trimmed.Length - 1)
            {
                string tail = trimmed[(lastColon + 1)..].Trim();
                if (LooksLikeBareToken(tail))
                    return true;
            }
            int firstColon = trimmed.IndexOf(':');
            if (firstColon > 0 && firstColon < trimmed.Length - 1)
            {
                string after = trimmed[(firstColon + 1)..].Trim();
                if (LooksLikeBareToken(after))
                    return true;
            }
        }
        return LooksLikeBareToken(trimmed);
    }

    public static string ExtractRawImportPayload(string? text)
    {
        if (text == null)
            return "";
        string trimmed = text.Trim();
        if (trimmed.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[7..].Trim();
        else if (trimmed.StartsWith("MCToken ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[8..].Trim();
        if (trimmed.Contains('\n') || trimmed.Contains('\t')
            || trimmed.Contains("__Host-MSAAUTH", StringComparison.Ordinal))
            return trimmed;
        int lastColon = trimmed.LastIndexOf(':');
        if (lastColon > 0 && lastColon < trimmed.Length - 1)
        {
            string tail = trimmed[(lastColon + 1)..].Trim();
            if (LooksLikeBareToken(tail))
                return tail;
        }
        int firstColon = trimmed.IndexOf(':');
        if (firstColon > 0 && firstColon < trimmed.Length - 1)
        {
            string after = trimmed[(firstColon + 1)..].Trim();
            if (LooksLikeBareToken(after))
                return after;
        }
        return trimmed;
    }

    private static bool LooksLikeBareToken(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Contains('\t') || token.Contains(' '))
            return false;
        if (token.StartsWith("eyJ", StringComparison.Ordinal))
        {
            int dot1 = token.IndexOf('.');
            return dot1 > 3 && token.IndexOf('.', dot1 + 1) > dot1 + 1;
        }
        if (token.StartsWith("M.C", StringComparison.Ordinal)
            || token.StartsWith("M.", StringComparison.Ordinal)
            || token.StartsWith("0.", StringComparison.Ordinal))
            return token.Length > 40;
        return false;
    }

    public static string FormatAccountType(string? rawType)
    {
        if (string.IsNullOrWhiteSpace(rawType))
            return "";
        string[] parts = Regex.Split(rawType.Trim(), "[_\\-]+");
        var sb = new StringBuilder();
        foreach (string part in parts)
        {
            if (part.Length == 0)
                continue;
            if (sb.Length > 0)
                sb.Append(' ');
            string lower = part.ToLowerInvariant();
            if (lower == "donutsmp")
                sb.Append("DonutSMP");
            else if (lower == "mfa")
                sb.Append("MFA");
            else if (lower == "nfa")
                sb.Append("NFA");
            else if (lower == "sfa")
                sb.Append("SFA");
            else if (Regex.IsMatch(lower, "^\\d+[km]$"))
                sb.Append(lower.ToUpperInvariant());
            else
            {
                sb.Append(char.ToUpperInvariant(lower[0]));
                if (lower.Length > 1)
                    sb.Append(lower[1..]);
            }
        }
        return sb.Length > 0 ? sb.ToString() : rawType;
    }

    public static string FormatCredits(double credits)
    {
        if (Math.Abs(credits - Math.Round(credits)) < 1e-6)
            return Math.Round(credits).ToString("0", CultureInfo.InvariantCulture);
        string formatted = credits.ToString("F2", CultureInfo.InvariantCulture);
        if (formatted.EndsWith('0'))
            formatted = formatted[..^1];
        return formatted;
    }

    public static string MaskApiKey(string? key)
    {
        if (key == null)
            return "";
        string trimmed = key.Trim();
        if (trimmed.Length == 0)
            return "";
        if (trimmed.Length <= 12)
            return "******";
        return trimmed[..3] + "..." + trimmed[^3..];
    }

    private static bool IsSensitiveKey(string? key)
    {
        if (key == null)
            return false;
        string lower = key.ToLowerInvariant();
        return lower.Contains("password")
            || lower.Contains("passphrase")
            || lower == "pass"
            || lower.EndsWith("_pass")
            || lower.Contains("pwd")
            || lower.Contains("cookie")
            || lower.Contains("token")
            || lower.Contains("secret")
            || lower.Contains("authorization")
            || lower.Contains("api_key")
            || lower.Contains("api-key")
            || lower.Contains("apikey")
            || lower.Contains("session")
            || lower.Contains("jwt")
            || lower.Contains("credential")
            || lower.Contains("bearer")
            || lower.Contains("refresh")
            || lower.Contains("xsts")
            || lower == "uhs";
    }

    private static bool IsSensitiveValue(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return false;
        string trimmed = value.Trim();
        if (trimmed.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[7..].Trim();
        else if (trimmed.StartsWith("MCToken ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[8..].Trim();
        return LooksLikeImportablePayload(trimmed);
    }

    private static JsonNode? RedactElement(JsonElement elem, int depth)
    {
        if (elem.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        if (depth > 8)
            return JsonValue.Create("[truncated]");
        if (elem.ValueKind == JsonValueKind.String)
        {
            string value = elem.GetString() ?? "";
            return JsonValue.Create(IsSensitiveValue(value) ? "[redacted]" : value);
        }
        if (elem.ValueKind == JsonValueKind.Number || elem.ValueKind == JsonValueKind.True
            || elem.ValueKind == JsonValueKind.False)
        {
            return JsonNode.Parse(elem.GetRawText());
        }
        if (elem.ValueKind == JsonValueKind.Array)
        {
            var array = new JsonArray();
            foreach (JsonElement item in elem.EnumerateArray())
                array.Add(RedactElement(item, depth + 1));
            return array;
        }
        if (elem.ValueKind == JsonValueKind.Object)
        {
            var obj = new JsonObject();
            foreach (JsonProperty property in elem.EnumerateObject())
            {
                if (IsSensitiveKey(property.Name))
                    obj[property.Name] = JsonValue.Create("[redacted]");
                else
                    obj[property.Name] = RedactElement(property.Value, depth + 1);
            }
            return obj;
        }
        return null;
    }

    private static void FlattenJson(string prefix, JsonElement elem, IDictionary<string, string> output, int depth)
    {
        if (elem.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined || depth > 5 || output.Count >= 64)
            return;
        if (elem.ValueKind is JsonValueKind.String or JsonValueKind.Number
            or JsonValueKind.True or JsonValueKind.False)
        {
            string key = prefix.Length == 0 ? "value" : prefix;
            string value = elem.ValueKind == JsonValueKind.String ? elem.GetString() ?? "" : elem.GetRawText();
            output[key] = IsSensitiveValue(value) ? "[redacted]" : value;
            return;
        }
        if (elem.ValueKind == JsonValueKind.Array)
        {
            int count = elem.GetArrayLength();
            if (count == 0)
            {
                if (prefix.Length > 0)
                    output[prefix] = "[]";
                return;
            }
            bool allPrimitive = true;
            foreach (JsonElement item in elem.EnumerateArray())
            {
                if (item.ValueKind is not (JsonValueKind.String or JsonValueKind.Number
                    or JsonValueKind.True or JsonValueKind.False))
                {
                    allPrimitive = false;
                    break;
                }
            }
            if (allPrimitive)
            {
                var sb = new StringBuilder();
                int index = 0;
                foreach (JsonElement item in elem.EnumerateArray())
                {
                    if (index++ > 0)
                        sb.Append(", ");
                    string val = item.ValueKind == JsonValueKind.String ? item.GetString() ?? "" : item.GetRawText();
                    sb.Append(IsSensitiveValue(val) ? "[redacted]" : val);
                }
                output[prefix.Length == 0 ? "items" : prefix] = sb.ToString();
            }
            else
            {
                int index = 0;
                foreach (JsonElement item in elem.EnumerateArray())
                {
                    if (output.Count >= 64)
                        break;
                    string nextPrefix = prefix.Length == 0 ? "[" + index + "]" : prefix + "[" + index + "]";
                    FlattenJson(nextPrefix, item, output, depth + 1);
                    index++;
                }
            }
            return;
        }
        if (elem.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in elem.EnumerateObject())
            {
                if (output.Count >= 64)
                    break;
                string key = property.Name;
                string path = prefix.Length == 0 ? key : prefix + "." + key;
                if (IsSensitiveKey(key))
                {
                    output[path] = "[redacted]";
                    continue;
                }
                FlattenJson(path, property.Value, output, depth + 1);
            }
        }
    }

    private static string FirstString(JsonElement primary, JsonElement? secondary, params string[] keys)
    {
        foreach (string key in keys)
        {
            string? value = ProviderHttp.OptString(primary, key, null);
            if (!string.IsNullOrWhiteSpace(value))
                return value.Trim();
        }
        if (secondary is { } other)
        {
            foreach (string key in keys)
            {
                string? value = ProviderHttp.OptString(other, key, null);
                if (!string.IsNullOrWhiteSpace(value))
                    return value.Trim();
            }
        }
        return "";
    }

    public static RaveAltsHistoryEntry? FindOrder(IReadOnlyList<RaveAltsHistoryEntry>? entries, string? orderId)
    {
        if (entries == null || entries.Count == 0)
            return null;
        string trimmedId = orderId?.Trim() ?? "";
        if (trimmedId.Length > 0)
        {
            foreach (RaveAltsHistoryEntry entry in entries)
            {
                if (trimmedId == entry.OrderId)
                    return entry;
            }
            return null;
        }
        return entries[0];
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _http.Dispose();
    }
}
