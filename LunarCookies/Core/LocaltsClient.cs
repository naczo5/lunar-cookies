using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace LunarCookies.Core;

public sealed class LocaltsException : Exception
{
    public LocaltsException(string message, string translationKey, params object[] args)
        : base(message)
    {
        TranslationKey = translationKey;
        Args = args ?? Array.Empty<object>();
    }

    public LocaltsException(string message, Exception? cause, string translationKey, params object[] args)
        : base(message, cause)
    {
        TranslationKey = translationKey;
        Args = args ?? Array.Empty<object>();
    }

    public string TranslationKey { get; }
    public object[] Args { get; }
}

public sealed class LocaltsMe
{
    public LocaltsMe(bool success, string username, long balance)
    {
        Success = success;
        Username = username ?? "";
        Balance = balance;
    }

    public bool Success { get; }
    public string Username { get; }
    public long Balance { get; }
}

public sealed class LocaltsProduct
{
    public LocaltsProduct(
        string id,
        string name,
        string description,
        string category,
        int priceInCredits,
        int stock,
        string type,
        string? logoUrl,
        IReadOnlyList<string>? tags,
        IReadOnlyDictionary<string, int>? quantityDiscounts)
    {
        Id = id ?? "";
        Name = name ?? "";
        Description = description ?? "";
        Category = category ?? "";
        PriceInCredits = priceInCredits;
        Stock = stock;
        Type = type ?? "";
        LogoUrl = logoUrl;
        Tags = tags ?? Array.Empty<string>();
        QuantityDiscounts = quantityDiscounts ?? new Dictionary<string, int>();
    }

    public string Id { get; }
    public string Name { get; }
    public string Description { get; }
    public string Category { get; }
    public int PriceInCredits { get; }
    public int Stock { get; }
    public string Type { get; }
    public string? LogoUrl { get; }
    public IReadOnlyList<string> Tags { get; }
    public IReadOnlyDictionary<string, int> QuantityDiscounts { get; }
}

public sealed class LocaltsPurchaseResult
{
    public LocaltsPurchaseResult(bool success, string orderId)
    {
        Success = success;
        OrderId = orderId ?? "";
    }

    public bool Success { get; }
    public string OrderId { get; }
}

public sealed class LocaltsOrderSummary
{
    public LocaltsOrderSummary(string id, string productId, string productType, long timestamp)
    {
        Id = id ?? "";
        ProductId = productId ?? "";
        ProductType = productType ?? "";
        Timestamp = timestamp;
    }

    public string Id { get; }
    public string ProductId { get; }
    public string ProductType { get; }
    public long Timestamp { get; }
}

public sealed class LocaltsOrdersPage
{
    public LocaltsOrdersPage(bool success, IReadOnlyList<LocaltsOrderSummary>? orders,
        int page, int size, int totalPages, int totalElements)
    {
        Success = success;
        Orders = orders ?? Array.Empty<LocaltsOrderSummary>();
        Page = page;
        Size = size;
        TotalPages = totalPages;
        TotalElements = totalElements;
    }

    public bool Success { get; }
    public IReadOnlyList<LocaltsOrderSummary> Orders { get; }
    public int Page { get; }
    public int Size { get; }
    public int TotalPages { get; }
    public int TotalElements { get; }
}

public sealed class LocaltsOrderItem
{
    public LocaltsOrderItem(string id, string content)
    {
        Id = id ?? "";
        Content = content ?? "";
    }

    public string Id { get; }
    public string Content { get; }
}

public sealed class LocaltsOrderReplacement
{
    public LocaltsOrderReplacement(string id, string status, int items)
    {
        Id = id ?? "";
        Status = status ?? "";
        Items = items;
    }

    public string Id { get; }
    public string Status { get; }
    public int Items { get; }
}

public sealed class LocaltsOrder
{
    public LocaltsOrder(bool success, string orderId, string status, string orderStatus,
        int? refundedCredits, int? refundedItems, LocaltsOrderReplacement? replacement,
        string? productName, IReadOnlyList<LocaltsOrderItem>? items)
    {
        Success = success;
        OrderId = orderId ?? "";
        Status = status ?? "";
        OrderStatus = orderStatus ?? "";
        RefundedCredits = refundedCredits;
        RefundedItems = refundedItems;
        Replacement = replacement;
        ProductName = productName;
        Items = items ?? Array.Empty<LocaltsOrderItem>();
    }

    public bool Success { get; }
    public string OrderId { get; }
    public string Status { get; }
    public string OrderStatus { get; }
    public int? RefundedCredits { get; }
    public int? RefundedItems { get; }
    public LocaltsOrderReplacement? Replacement { get; }
    public string? ProductName { get; }
    public IReadOnlyList<LocaltsOrderItem> Items { get; }

    public bool HasPackagedItems
    {
        get
        {
            if ("REFUNDED".Equals(OrderStatus, StringComparison.OrdinalIgnoreCase))
                return false;
            return "PACKAGED".Equals(Status, StringComparison.OrdinalIgnoreCase) && Items.Count > 0;
        }
    }
}

public sealed class LocaltsReplacementResult
{
    public LocaltsReplacementResult(bool success, string replacementId, string? redirect)
    {
        Success = success;
        ReplacementId = replacementId ?? "";
        Redirect = redirect;
    }

    public bool Success { get; }
    public string ReplacementId { get; }
    public string? Redirect { get; }
}

/// <summary>
/// Client for the Localts marketplace REST API (https://localts.store/v1).
/// Supports user profile/balance, products, purchases, order history, packaged
/// account delivery and replacement requests.
/// </summary>
public sealed class LocaltsClient : IDisposable
{
    public const string DefaultBaseUrl = "https://localts.store/v1";
    public const int TimeoutMs = ProviderHttp.TimeoutMs;
    public const string UserAgent = ProviderHttp.UserAgent;

    private readonly string _apiKey;
    private readonly string _baseUrl;
    private readonly HttpClient _http;
    private bool _disposed;

    public LocaltsClient(string? apiKey) : this(apiKey, DefaultBaseUrl, null) {}

    public LocaltsClient(string? apiKey, string? baseUrl, HttpMessageHandler? handler = null)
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
            throw new LocaltsException("Localts API key is required for this action.", "ias.error.localts.missingKey");
    }

    public Task<LocaltsMe> GetMeAsync(CancellationToken ct = default) => GetMeCoreAsync(ct);

    private async Task<LocaltsMe> GetMeCoreAsync(CancellationToken ct)
    {
        RequireApiKey();
        using JsonDocument doc = await SendJsonAsync("GET", _baseUrl + "/me", null,
            "GET /v1/me", ct).ConfigureAwait(false);
        try
        {
            return ParseMe(doc.RootElement);
        }
        catch (Exception ex) when (ex is not LocaltsException)
        {
            throw InvalidResponse("profile");
        }
    }

    public async Task<List<LocaltsProduct>> GetProductsAsync(CancellationToken ct = default)
    {
        using JsonDocument doc = await SendJsonAsync("GET", _baseUrl + "/products", null,
            "GET /v1/products", ct).ConfigureAwait(false);
        try
        {
            return ParseProducts(doc.RootElement);
        }
        catch (Exception ex) when (ex is not LocaltsException)
        {
            throw InvalidResponse("products");
        }
    }

    public async Task<LocaltsPurchaseResult> PurchaseAsync(string productId, int amount, CancellationToken ct = default)
    {
        RequireApiKey();
        string trimmedProductId = productId?.Trim() ?? "";
        if (trimmedProductId.Length == 0)
            throw new ArgumentException("Product ID must not be empty.", nameof(productId));
        if (amount < 1)
            throw new ArgumentOutOfRangeException(nameof(amount), "Amount must be at least 1: " + amount);
        string path = _baseUrl + "/products/" + UrlEncode(trimmedProductId) + "/purchase?amount="
            + amount.ToString(CultureInfo.InvariantCulture);
        using JsonDocument doc = await SendJsonAsync("POST", path, null,
            "POST /v1/products/.../purchase", ct).ConfigureAwait(false);
        try
        {
            return ParsePurchaseResult(doc.RootElement);
        }
        catch (Exception ex) when (ex is not LocaltsException)
        {
            throw InvalidResponse("purchase result");
        }
    }

    public async Task<LocaltsOrdersPage> GetOrdersAsync(int page, int size, CancellationToken ct = default)
    {
        RequireApiKey();
        int safePage = Math.Max(0, page);
        int safeSize = Math.Max(1, Math.Min(100, size));
        string url = _baseUrl + "/orders?page=" + safePage.ToString(CultureInfo.InvariantCulture)
            + "&size=" + safeSize.ToString(CultureInfo.InvariantCulture);
        using JsonDocument doc = await SendJsonAsync("GET", url, null,
            "GET /v1/orders", ct).ConfigureAwait(false);
        try
        {
            return ParseOrdersPage(doc.RootElement);
        }
        catch (Exception ex) when (ex is not LocaltsException)
        {
            throw InvalidResponse("orders");
        }
    }

    public async Task<List<LocaltsOrderSummary>> ListAllOrdersAsync(CancellationToken ct = default)
    {
        var all = new List<LocaltsOrderSummary>();
        int pageIndex = 0;
        while (pageIndex < 1000)
        {
            LocaltsOrdersPage result = await GetOrdersAsync(pageIndex, 100, ct).ConfigureAwait(false);
            if (result.Orders.Count == 0)
                break;
            all.AddRange(result.Orders);
            pageIndex++;
            int totalPages = result.TotalPages;
            if (totalPages > 0 && pageIndex >= totalPages)
                break;
            if (result.Size > 0 && result.Orders.Count < result.Size)
                break;
        }
        return all;
    }

    public async Task<LocaltsOrder> GetOrderAsync(string orderId, CancellationToken ct = default)
    {
        RequireApiKey();
        string url = _baseUrl + "/orders/get-order?id=" + UrlEncode(orderId?.Trim() ?? "");
        using JsonDocument doc = await SendJsonAsync("GET", url, null,
            "GET /v1/orders/get-order", ct).ConfigureAwait(false);
        try
        {
            return ParseOrder(doc.RootElement);
        }
        catch (Exception ex) when (ex is not LocaltsException)
        {
            throw InvalidResponse("order details");
        }
    }

    public async Task<LocaltsReplacementResult> RequestReplacementAsync(
        string orderId,
        string details,
        int amount,
        string? issue,
        IReadOnlyList<string>? files = null,
        CancellationToken ct = default)
    {
        RequireApiKey();
        string trimmedOrderId = orderId?.Trim() ?? "";
        if (trimmedOrderId.Length == 0)
            throw new ArgumentException("Order ID must not be empty.", nameof(orderId));
        if (amount < 1)
            throw new ArgumentOutOfRangeException(nameof(amount), "Amount must be at least 1: " + amount);

        string url = _baseUrl + "/orders/" + UrlEncode(trimmedOrderId) + "/replace";
        string boundary = "----CookieIASBoundary" + Guid.NewGuid().ToString("N");
        using MultipartFormDataContent content = BuildMultipartContent(boundary, details, amount, issue, files ?? Array.Empty<string>());
        using JsonDocument doc = await SendJsonAsync("POST", url, content,
            "POST /v1/orders/.../replace", ct).ConfigureAwait(false);
        try
        {
            return ParseReplacementResult(doc.RootElement);
        }
        catch (Exception ex) when (ex is not LocaltsException)
        {
            throw InvalidResponse("replacement result");
        }
    }

    public static List<string> ExtractOrderAccounts(LocaltsOrder? order) =>
        ExtractOrderAccountContents(order);

    public static List<string> ExtractOrderAccountContents(LocaltsOrder? order)
    {
        var list = new List<string>();
        if (order == null || !order.HasPackagedItems)
            return list;
        foreach (LocaltsOrderItem item in order.Items)
        {
            string content = item.Content.Trim();
            if (content.Length > 0)
                list.Add(content);
        }
        return list;
    }

    // Response bodies and transport exceptions may contain credentials. Only pass
    // locally defined descriptions and status codes to the UI and diagnostic log.
    private static LocaltsException InvalidResponse(string operation)
    {
        string message = $"Invalid Localts response for {operation}.";
        return new LocaltsException(message, "ias.error.localts.failed", message);
    }

    private async Task<JsonDocument> SendJsonAsync(string method, string url, HttpContent? content,
        string operation, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(new HttpMethod(method), url);
            if (_apiKey.Length > 0)
                req.Headers.TryAddWithoutValidation("X-API-Key", _apiKey);
            if (content != null)
                req.Content = content;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeoutMs);
            using HttpResponseMessage resp = await _http.SendAsync(req, timeout.Token).ConfigureAwait(false);
            int code = (int)resp.StatusCode;
            if (code < 200 || code >= 300)
                await HandleHttpErrorAsync(resp, code, timeout.Token).ConfigureAwait(false);

            string respBody = await resp.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            JsonDocument doc = JsonDocument.Parse(respBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                doc.Dispose();
                throw InvalidResponse(operation);
            }
            try
            {
                CheckBodyError(doc.RootElement);
                return doc;
            }
            catch
            {
                doc.Dispose();
                throw;
            }
        }
        catch (LocaltsException)
        {
            throw;
        }
        catch (JsonException)
        {
            throw InvalidResponse(operation);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new LocaltsException("Localts request timed out.", "ias.error.localts.network",
                "Request timed out.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new LocaltsException("Localts request failed.", "ias.error.localts.network",
                "Request failed.");
        }
    }

    private static void CheckBodyError(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            return;
        if (obj.TryGetProperty("success", out JsonElement successElem)
            && successElem.ValueKind == JsonValueKind.False)
        {
            string error = ProviderHttp.OptString(obj, "error", "Operation failed") ?? "Operation failed";
            if (IsOutOfStock(error))
                throw new LocaltsException("Out of stock.", "ias.localts.buy.outOfStock");
            throw new LocaltsException("Localts operation failed.", "ias.error.localts.failed", "Operation failed.");
        }
    }

    private async Task HandleHttpErrorAsync(HttpResponseMessage resp, int code, CancellationToken ct)
    {
        if (code == 401)
            throw new LocaltsException("Invalid or missing Localts API key (HTTP 401).", "ias.error.localts.unauthorized");
        if (code == 403)
            throw new LocaltsException("Access forbidden to Localts resource (HTTP 403).", "ias.error.localts.forbidden");
        if (code == 404)
            throw new LocaltsException("Localts resource not found (HTTP 404).", "ias.error.localts.notFound");
        if (code == 429)
            throw new LocaltsException("Rate limited by Localts (HTTP 429).", "ias.error.rateLimited");

        string errText = "";
        try
        {
            errText = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            // Ignore error-body read failures and fall back to the HTTP status.
        }

        string? extracted = null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(errText);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                extracted = ProviderHttp.OptString(doc.RootElement, "error",
                    ProviderHttp.OptString(doc.RootElement, "message", null));
            }
        }
        catch
        {
            // Non-JSON error body.
        }

        if (IsOutOfStock(extracted))
            throw new LocaltsException("Out of stock.", "ias.localts.buy.outOfStock");
        throw new LocaltsException("Localts server returned HTTP " + code, "ias.error.localts.http", code);
    }

    private static bool IsOutOfStock(string? message)
    {
        if (message == null)
            return false;
        string lower = message.ToLowerInvariant();
        return lower.Contains("out of stock")
            || lower.Contains("sold out")
            || lower.Contains("no stock")
            || lower.Contains("not enough stock")
            || lower.Contains("insufficient stock");
    }

    public static LocaltsMe ParseMe(JsonElement obj)
    {
        bool success = ProviderHttp.OptBoolean(obj, "success", true);
        string username = ProviderHttp.OptString(obj, "username", "") ?? "";
        long balance = ProviderHttp.OptLong(obj, "balance", 0L);
        return new LocaltsMe(success, username, balance);
    }

    public static List<LocaltsProduct> ParseProducts(JsonElement obj)
    {
        var result = new List<LocaltsProduct>();
        if (obj.ValueKind != JsonValueKind.Object)
            return result;
        JsonElement array;
        if (obj.TryGetProperty("products", out JsonElement products) && products.ValueKind == JsonValueKind.Array)
            array = products;
        else if (obj.TryGetProperty("data", out JsonElement data) && data.ValueKind == JsonValueKind.Array)
            array = data;
        else
            return result;

        foreach (JsonElement elem in array.EnumerateArray())
        {
            if (elem.ValueKind != JsonValueKind.Object)
                continue;
            JsonElement p = elem;
            string id = ProviderHttp.OptString(p, "id", "") ?? "";
            string name = ProviderHttp.OptString(p, "name", "") ?? "";
            string description = ProviderHttp.OptString(p, "description", "") ?? "";
            string category = ProviderHttp.OptString(p, "category", "") ?? "";
            int price = ProviderHttp.OptInt(p, "priceInCredits", 0);
            int stock = ProviderHttp.OptInt(p, "stock", -1);
            string type = ProviderHttp.OptString(p, "type", "text") ?? "text";
            string? logoUrl = ProviderHttp.OptNullableString(p, "logoUrl");

            var tags = new List<string>();
            if (p.TryGetProperty("tags", out JsonElement tagsElem) && tagsElem.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement tag in tagsElem.EnumerateArray())
                {
                    if (tag.ValueKind is JsonValueKind.String or JsonValueKind.Number
                        or JsonValueKind.True or JsonValueKind.False)
                        tags.Add(tag.ValueKind == JsonValueKind.String ? tag.GetString() ?? "" : tag.GetRawText());
                }
            }

            var discounts = new Dictionary<string, int>(StringComparer.Ordinal);
            if (p.TryGetProperty("quantityDiscounts", out JsonElement discountsElem)
                && discountsElem.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in discountsElem.EnumerateObject())
                {
                    if (ProviderHttp.TryReadInt(property.Value, out int amount))
                        discounts[property.Name] = amount;
                }
            }

            result.Add(new LocaltsProduct(id, name, description, category, price, stock, type, logoUrl, tags, discounts));
        }
        return result;
    }

    public static LocaltsPurchaseResult ParsePurchaseResult(JsonElement obj)
    {
        bool success = ProviderHttp.OptBoolean(obj, "success", true);
        string orderId = ProviderHttp.OptString(obj, "orderId",
            ProviderHttp.OptString(obj, "order-id", "")) ?? "";
        return new LocaltsPurchaseResult(success, orderId);
    }

    public static LocaltsOrdersPage ParseOrdersPage(JsonElement obj)
    {
        bool success = ProviderHttp.OptBoolean(obj, "success", true);
        int page = ProviderHttp.OptInt(obj, "page", 0);
        int size = ProviderHttp.OptInt(obj, "size", 0);
        int totalPages = ProviderHttp.OptInt(obj, "totalPages", 0);
        int totalElements = ProviderHttp.OptInt(obj, "totalElements", 0);
        var list = new List<LocaltsOrderSummary>();
        if (obj.ValueKind == JsonValueKind.Object
            && obj.TryGetProperty("orders", out JsonElement orders)
            && orders.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement elem in orders.EnumerateArray())
            {
                if (elem.ValueKind != JsonValueKind.Object)
                    continue;
                string id = ProviderHttp.OptString(elem, "id", "") ?? "";
                string productId = ProviderHttp.OptString(elem, "productId", "") ?? "";
                string productType = ProviderHttp.OptString(elem, "productType", "Text") ?? "Text";
                long timestamp = ProviderHttp.OptLong(elem, "timestamp", 0L);
                list.Add(new LocaltsOrderSummary(id, productId, productType, timestamp));
            }
        }
        return new LocaltsOrdersPage(success, list, page, size, totalPages, totalElements);
    }

    public static LocaltsOrder ParseOrder(JsonElement obj)
    {
        bool success = ProviderHttp.OptBoolean(obj, "success", true);
        string orderId = ProviderHttp.OptString(obj, "order-id",
            ProviderHttp.OptString(obj, "orderId", "")) ?? "";
        string status = ProviderHttp.OptString(obj, "status", "PENDING") ?? "PENDING";
        string orderStatus = ProviderHttp.OptString(obj, "order-status",
            ProviderHttp.OptString(obj, "orderStatus", status)) ?? status;
        int? refundedCredits = ProviderHttp.OptNullableInt(obj, "refunded-credits")
            ?? ProviderHttp.OptNullableInt(obj, "refundedCredits");
        int? refundedItems = ProviderHttp.OptNullableInt(obj, "refunded-items")
            ?? ProviderHttp.OptNullableInt(obj, "refundedItems");
        string? productName = ProviderHttp.OptNullableString(obj, "product-name")
            ?? ProviderHttp.OptNullableString(obj, "productName");

        LocaltsOrderReplacement? replacement = null;
        if (obj.ValueKind == JsonValueKind.Object
            && obj.TryGetProperty("replacement", out JsonElement replacementElem)
            && replacementElem.ValueKind == JsonValueKind.Object)
        {
            replacement = new LocaltsOrderReplacement(
                ProviderHttp.OptString(replacementElem, "id", "") ?? "",
                ProviderHttp.OptString(replacementElem, "status", "OPEN") ?? "OPEN",
                ProviderHttp.OptInt(replacementElem, "items", 0));
        }

        var items = new List<LocaltsOrderItem>();
        if (obj.ValueKind == JsonValueKind.Object
            && obj.TryGetProperty("items", out JsonElement itemsElem)
            && itemsElem.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement elem in itemsElem.EnumerateArray())
            {
                if (elem.ValueKind != JsonValueKind.Object)
                    continue;
                items.Add(new LocaltsOrderItem(
                    ProviderHttp.OptString(elem, "id", "") ?? "",
                    ProviderHttp.OptString(elem, "content", "") ?? ""));
            }
        }
        return new LocaltsOrder(success, orderId, status, orderStatus, refundedCredits, refundedItems,
            replacement, productName, items);
    }

    public static LocaltsReplacementResult ParseReplacementResult(JsonElement obj)
    {
        bool success = ProviderHttp.OptBoolean(obj, "success", true);
        string replacementId = ProviderHttp.OptString(obj, "replacementId",
            ProviderHttp.OptString(obj, "replacement-id", "")) ?? "";
        string? redirect = ProviderHttp.OptNullableString(obj, "redirect");
        return new LocaltsReplacementResult(success, replacementId, redirect);
    }

    private static string UrlEncode(string? value) =>
        Uri.EscapeDataString(value ?? "");

    private static MultipartFormDataContent BuildMultipartContent(string boundary, string details, int amount,
        string? issue, IReadOnlyList<string> files)
    {
        var multipart = new MultipartFormDataContent(boundary);
        try
        {
            void AddField(string name, string value)
            {
                var field = new ByteArrayContent(Encoding.UTF8.GetBytes(value));
                field.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
                {
                    Name = "\"" + name + "\""
                };
                multipart.Add(field);
            }

            AddField("details", details ?? "");
            AddField("amount", amount.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrWhiteSpace(issue))
                AddField("issue", issue.Trim());

            foreach (string path in files)
            {
                if (string.IsNullOrWhiteSpace(path))
                    continue;
                if (!File.Exists(path))
                {
                    throw new LocaltsException("Proof file not found.",
                        "ias.error.localts.failed", "Proof file not found.");
                }
                try
                {
                    string filename = Path.GetFileName(path)
                        .Replace("\"", "_")
                        .Replace("\r", "_")
                        .Replace("\n", "_");
                    var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                        bufferSize: 81920, useAsync: true);
                    var fileContent = new StreamContent(stream);
                    fileContent.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
                    {
                        Name = "\"files\"",
                        FileName = "\"" + filename + "\""
                    };
                    fileContent.Headers.ContentType = new MediaTypeHeaderValue(GuessMimeType(path));
                    multipart.Add(fileContent);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    throw new LocaltsException("Unable to read proof file.",
                        "ias.error.localts.failed", "Unable to read proof file.");
                }
            }
            return multipart;
        }
        catch
        {
            multipart.Dispose();
            throw;
        }
    }

    private static string GuessMimeType(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".mp4" => "video/mp4",
            ".webm" => "video/webm",
            ".txt" => "text/plain",
            ".json" => "application/json",
            _ => "application/octet-stream"
        };

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _http.Dispose();
    }
}
