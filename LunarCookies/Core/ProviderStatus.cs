using System.Globalization;

namespace LunarCookies.Core;

/// <summary>
/// UI-independent status banner message produced by provider operations.
/// </summary>
public sealed class ProviderStatus
{
    public enum Tone
    {
        Info,
        Success,
        Warning,
        Error
    }

    public static readonly ProviderStatus Empty = new(Tone.Info, null, "", Array.Empty<object>());

    private ProviderStatus(Tone tone, string? translationKey, string literal, object[] args)
    {
        Kind = tone;
        TranslationKey = translationKey;
        Literal = literal ?? "";
        Args = args ?? Array.Empty<object>();
    }

    public Tone Kind { get; }
    public string? TranslationKey { get; }
    public string Literal { get; }
    public object[] Args { get; }

    public static ProviderStatus Translatable(Tone tone, string key, params object[] args) =>
        new(tone, key, "", args);

    public static ProviderStatus LiteralStatus(Tone tone, string text) =>
        new(tone, null, text, Array.Empty<object>());

    public static ProviderStatus FromThrowable(Exception? exception, string? translationKey, object[]? args = null)
    {
        if (!string.IsNullOrEmpty(translationKey))
            return Translatable(Tone.Error, translationKey, args ?? Array.Empty<object>());
        if (exception == null)
            return LiteralStatus(Tone.Error, "Unknown error");
        string? message = exception.Message;
        return LiteralStatus(Tone.Error, !string.IsNullOrEmpty(message) ? message : exception.ToString());
    }

    public bool IsTranslatable => !string.IsNullOrEmpty(TranslationKey);

    public bool IsEmpty => !IsTranslatable && string.IsNullOrEmpty(Literal);

    public string Describe()
    {
        if (!IsTranslatable)
            return Literal;
        string format = ProviderText.TryGetValue(TranslationKey!, out string? text)
            ? text :
            TranslationKey!;
        if (Args.Length == 0)
            return format;
        try
        {
            return string.Format(CultureInfo.InvariantCulture, format, Args);
        }
        catch (FormatException)
        {
            return format;
        }
    }

    private static readonly Dictionary<string, string> ProviderText = new(StringComparer.Ordinal)
    {
        ["ias.error.localts.missingKey"] = "Localts API key is not configured.",
        ["ias.error.localts.unauthorized"] = "Invalid or expired Localts API key (HTTP 401).",
        ["ias.error.localts.forbidden"] = "Access forbidden to Localts resource (HTTP 403).",
        ["ias.error.localts.notFound"] = "Localts order or resource not found (HTTP 404).",
        ["ias.error.localts.http"] = "Localts returned error status HTTP {0}.",
        ["ias.error.localts.failed"] = "Localts API error: {0}",
        ["ias.error.localts.network"] = "Failed to connect to Localts: {0}",
        ["ias.error.rateLimited"] = "Rate limited by the provider (HTTP 429). Wait a bit and try again.",
        ["ias.localts.buy.outOfStock"] = "This product is currently out of stock.",
        ["ias.localts.connecting"] = "Connecting to Localts...",
        ["ias.localts.loading"] = "Loading Localts account & orders...",
        ["ias.localts.connected"] = "Connected as {0} ({1} credits)",
        ["ias.localts.userInfo"] = "{0} | {1} credits (${2})",
        ["ias.localts.ready"] = "{0} accounts ready across {1} packaged order(s)",
        ["ias.localts.ready.partial"] = "{0} accounts ready across {1} packaged order(s). {2} order(s) could not be loaded.",
        ["ias.localts.buy.noProducts"] = "No products available currently.",
        ["ias.localts.buy.product"] = "{0} — {1} credits ({2} in stock)",
        ["ias.localts.buy.price"] = "{0} credits ({1} in stock)",
        ["ias.localts.buy.purchasing"] = "Purchasing and importing account(s)...",
        ["ias.localts.buy.pending"] = "Purchase complete, but no account was delivered yet. Click Refresh to retrieve it.",
        ["ias.localts.buy.deliveryFailed"] = "Purchased (Order {0}), but delivery failed: {1}. Click Refresh to retrieve.",
        ["ias.localts.buy.deferred"] = "Delivered {0} account(s). Use Import Accounts from the Localts menu to import.",
        ["ias.localts.buy.success"] = "Purchased {0} account(s) and ready to import.",
        ["ias.localts.buy.insufficient"] = "Insufficient credits! Need {0} credits, have {1}.",
        ["ias.ravealts.connecting"] = "Connecting to RaveAlts...",
        ["ias.ravealts.loading"] = "Loading RaveAlts balance, stock & history...",
        ["ias.ravealts.loadingStock"] = "Loading RaveAlts stock...",
        ["ias.ravealts.credits"] = "Available Credits: {0}",
        ["ias.ravealts.ready"] = "{0} in stock across {1} types · {2} recent order(s)",
        ["ias.ravealts.ready.noHistory"] = "{0} in stock across {1} types (history unavailable)",
        ["ias.ravealts.history.loading"] = "Loading purchase history...",
        ["ias.ravealts.history.loaded"] = "Loaded {0} recent purchase(s).",
        ["ias.ravealts.history.empty"] = "No recent purchases found for this API key.",
        ["ias.ravealts.buy.noStock"] = "No stock entries returned by RaveAlts.",
        ["ias.ravealts.buy.stockLine"] = "{0} · {1} in stock",
        ["ias.ravealts.buy.needKey"] = "Save an API key first to purchase accounts.",
        ["ias.ravealts.buy.purchasing"] = "Purchasing & validating account(s)...",
        ["ias.ravealts.buy.delivered"] = "Delivered {0} account(s).",
        ["ias.ravealts.buy.partialRefund"] = "Delivered {0} account(s) · {1} credits auto-refunded.",
        ["ias.ravealts.buy.refunded"] = "All accounts failed validation. Full refund issued ({0} credits).",
        ["ias.ravealts.buy.validating"] = "Order {0} is validating — polling history...",
        ["ias.ravealts.buy.checkingStatus"] = "Checking order validation status...",
        ["ias.ravealts.buy.stillValidating"] = "Order is still validating. Check again shortly.",
        ["ias.ravealts.buy.validatingTimeout"] = "Still validating. Use Check Status or Purchase History to retrieve when ready.",
        ["ias.ravealts.buy.emptyDelivery"] = "Purchase completed, but no accounts were returned. Check Purchase History.",
        ["ias.ravealts.copied"] = "Copied {0} account(s) to clipboard.",
        ["ias.ravealts.data.enterEmail"] = "Enter a purchased account email address.",
        ["ias.ravealts.data.loading"] = "Fetching cached account data...",
        ["ias.ravealts.data.loaded"] = "Loaded {0} field(s).",
        ["ias.ravealts.data.empty"] = "No fields returned in cached account data.",
        ["ias.ravealts.data.notFound"] = "No cached validation data found for that email (may be >24h old).",
        ["ias.ravealts.data.copied"] = "Copied account data JSON to clipboard.",
        ["ias.error.ravealts.missingKey"] = "RaveAlts API key is not configured.",
        ["ias.error.ravealts.invalidKey"] = "Invalid or missing RaveAlts API key (401).",
        ["ias.error.ravealts.rateLimited"] = "Rate limited by RaveAlts (429). Wait a moment and retry.",
        ["ias.error.ravealts.invalidInput"] = "Invalid RaveAlts request: {0}",
        ["ias.error.ravealts.insufficientBalance"] = "Insufficient RaveAlts credits for this purchase (402).",
        ["ias.error.ravealts.outOfStock"] = "Requested RaveAlts account type is out of stock (409).",
        ["ias.error.ravealts.notFound"] = "RaveAlts resource not found (404).",
        ["ias.error.ravealts.internalError"] = "RaveAlts server error (500). Try again later.",
        ["ias.error.ravealts.http"] = "RaveAlts returned HTTP {0}.",
        ["ias.error.ravealts.failed"] = "RaveAlts API error: {0}",
        ["ias.error.ravealts.network"] = "Failed to connect to RaveAlts: {0}"
    };
}
