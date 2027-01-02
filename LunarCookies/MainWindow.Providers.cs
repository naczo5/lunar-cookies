using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using LunarCookies.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace LunarCookies;

public sealed partial class MainWindow
{
    private enum ProviderPanel
    {
        Hub,
        LocaltsKey,
        LocaltsOverview,
        LocaltsBuy,
        LocaltsOrders,
        RaveAltsKey,
        RaveAltsOverview,
        RaveAltsBuy,
        RaveAltsDelivery,
        RaveAltsHistory,
        RaveAltsAccountData
    }

    private sealed record ProviderImportOutcome(
        int Imported,
        int Total,
        List<string> FailedLabels,
        HashSet<string> SucceededPayloads);

    private readonly SocketsHttpHandler _providerHttpHandler = new()
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    };

    private ProviderPanel _providerPanel = ProviderPanel.Hub;
    private bool _providerOperationBusy;
    private bool _updatingProviderUi;

    // Localts state
    private LocaltsMe? _localtsUser;
    private readonly List<LocaltsProduct> _localtsProducts = new();
    private int _localtsSelectedProductIndex;
    private int _localtsPurchaseQty = 1;
    private readonly List<string> _localtsPackagedAccounts = new();
    private readonly List<string> _localtsDeferredDeliveries = new();
    private int _localtsPackagedOrdersCount;
    private readonly List<LocaltsOrderSummary> _localtsOrders = new();
    private LocaltsOrder? _localtsSelectedOrder;
    private int _localtsSelectedOrderIndex = -1;
    private readonly List<string> _localtsReplacementFiles = new();
    private string? _localtsReplacementRedirect;
    private bool _localtsLoading;
    private bool _localtsPurchasing;
    private ProviderStatus _localtsStatus = ProviderStatus.Empty;
    private ProviderStatus _localtsOrdersStatus = ProviderStatus.Empty;
    private ProviderStatus _localtsReplaceStatus = ProviderStatus.Empty;

    // RaveAlts state
    private RaveAltsKeyInfo? _raveAltsKeyInfo;
    private RaveAltsStock? _raveAltsStock;
    private readonly List<RaveAltsStockItem> _raveAltsStockItems = new();
    private readonly List<RaveAltsHistoryEntry> _raveAltsHistory = new();
    private RaveAltsPurchaseResult? _raveAltsLastPurchase;
    private bool _raveAltsHasPendingValidation;
    private string? _raveAltsPendingValidationOrderId;
    private int _raveAltsSelectedTypeIndex;
    private int _raveAltsPurchaseQty = 1;
    private int _raveAltsSelectedHistoryIndex;
    private readonly List<string> _raveAltsContextEmails = new();
    private int _raveAltsSelectedEmailIndex;
    private string _raveAltsSavedEmailInput = "";
    private RaveAltsAccountData? _raveAltsAccountData;
    private readonly List<string> _raveAltsAccountDataLines = new();
    private int _raveAltsDataPage;
    private int _raveAltsDataVersion;
    private readonly List<string> _raveAltsDeferredDeliveries = new();
    private ProviderPanel _raveAltsDataReturnPanel = ProviderPanel.RaveAltsOverview;
    private bool _raveAltsLoading;
    private bool _raveAltsPurchasing;
    private bool _raveAltsPollingValidation;
    private CancellationTokenSource? _raveAltsPollCts;
    private int _raveAltsPollGeneration;
    private ProviderStatus _raveAltsStatus = ProviderStatus.Empty;
    private ProviderStatus _raveAltsDataStatus = ProviderStatus.Empty;

    private LocaltsClient CreateLocaltsClient(string? apiKey) =>
        new(apiKey, LocaltsClient.DefaultBaseUrl, _providerHttpHandler);

    private RaveAltsClient CreateRaveAltsClient(string? apiKey) =>
        new(apiKey, RaveAltsClient.DefaultBaseUrl, _providerHttpHandler);

    private void InitializeProviders()
    {
        _providerPanel = ProviderPanel.Hub;
        RaveAltsEmailBox.TextChanging += (sender, _) =>
        {
            if (sender.Text.Trim() != _raveAltsSavedEmailInput)
                _raveAltsSavedEmailInput = "";
            ClearRaveAltsAccountData();
            RaveAltsDataLinesText.Text = "";
            RaveAltsDataPageText.Text = "";
            RaveAltsDataStatusText.Text = "";
        };
        UpdateProviderUi();
    }

    private void StopProviderPollingOnClose()
    {
        _raveAltsPollGeneration++;
        var cts = _raveAltsPollCts;
        _raveAltsPollCts = null;
        try { cts?.Cancel(); } catch { }
        _raveAltsPollingValidation = false;
        _raveAltsHasPendingValidation = false;
        _raveAltsPendingValidationOrderId = null;
    }

    private void OpenProviders_Click(object sender, RoutedEventArgs e)
    {
        MainNavigation.SelectedItem = ProvidersNavigationItem;
    }

    private void ProviderHub_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
            return;
        ShowProviderPanel(ProviderPanel.Hub);
    }

    private void ShowProviderPanel(ProviderPanel panel)
    {
        if (_providerPanel == ProviderPanel.RaveAltsBuy && panel != ProviderPanel.RaveAltsBuy)
            StopRaveAltsPolling();
        _providerPanel = panel;
        if (panel == ProviderPanel.LocaltsKey)
            LocaltsKeyBox.Password = _settings.LocaltsApiKey ?? "";
        if (panel == ProviderPanel.RaveAltsKey)
            RaveAltsKeyBox.Password = _settings.RaveAltsApiKey ?? "";
        UpdateProviderUi();
    }

    private bool HasLocaltsKey() => !string.IsNullOrWhiteSpace(_settings.LocaltsApiKey);
    private bool HasRaveAltsKey() => !string.IsNullOrWhiteSpace(_settings.RaveAltsApiKey);

    private bool SaveSettings()
    {
        try
        {
            _settingsStore.Save(_settings);
            return true;
        }
        catch (Exception ex)
        {
            Log($"Unable to save settings: {ex.Message}");
            ShowNotice("Settings not saved", ex.Message, InfoBarSeverity.Warning);
            return false;
        }
    }

    private static ProviderStatus TranslateStatus(Exception ex)
    {
        if (ex is LocaltsException le)
            return ProviderStatus.FromThrowable(ex, le.TranslationKey, le.Args);
        if (ex is RaveAltsException re)
            return ProviderStatus.FromThrowable(ex, re.TranslationKey, re.Args);
        return ProviderStatus.FromThrowable(ex, null, null);
    }

    private static void RemoveDeferred(List<string> deferred, HashSet<string> succeeded)
    {
        if (succeeded.Count > 0)
            deferred.RemoveAll(succeeded.Contains);
    }

    private async Task RunProviderOperationAsync(Func<Task> action)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _isShuttingDown)
            return;
        _providerOperationBusy = true;
        SetBusy(true);
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (_isShuttingDown || _lifetime.IsCancellationRequested)
        {
            // Window is closing.
        }
        catch (Exception ex)
        {
            string safe = TranslateStatus(ex).Describe();
            Log($"Provider error: {safe}");
            ShowNotice("Provider error", safe, InfoBarSeverity.Error);
        }
        finally
        {
            _providerOperationBusy = false;
            if (!_isShuttingDown && !_lifetime.IsCancellationRequested)
            {
                SetBusy(false);
                SyncConnectionStatus();
                UpdateProviderUi();
            }
        }
    }

    private bool CopyTextToClipboard(string text, bool sensitive = false)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            if (sensitive)
            {
                Clipboard.SetContentWithOptions(package, new ClipboardContentOptions
                {
                    IsAllowedInHistory = false,
                    IsRoamable = false
                });
            }
            else
            {
                Clipboard.SetContent(package);
            }
            return true;
        }
        catch (Exception ex)
        {
            Log($"Clipboard copy failed: {ex.Message}");
            ShowNotice("Copy failed", ex.Message, InfoBarSeverity.Warning);
            return false;
        }
    }

    private static bool TryBuildSafeLocaltsUrl(string? redirect, out string safeUrl)
    {
        safeUrl = "";
        if (string.IsNullOrWhiteSpace(redirect))
            return false;
        string trimmed = redirect.Trim();
        string candidate = trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : trimmed.StartsWith('/') ? "https://localts.store" + trimmed : "https://localts.store/" + trimmed;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri))
            return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!string.IsNullOrEmpty(uri.UserInfo))
            return false;
        if (!uri.Host.Equals("localts.store", StringComparison.OrdinalIgnoreCase)
            && !uri.Host.EndsWith(".localts.store", StringComparison.OrdinalIgnoreCase))
            return false;
        safeUrl = uri.AbsoluteUri;
        return true;
    }

    private void OpenExternalUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true,
                Verb = "open"
            });
        }
        catch (Exception ex)
        {
            Log($"Unable to open link: {ex.Message}");
            ShowNotice("Unable to open link", ex.Message, InfoBarSeverity.Warning);
        }
    }

    private void UpdateProviderUi()
    {
        if (_isShuttingDown)
            return;
        _updatingProviderUi = true;
        try
        {
            ProviderHubPanel.Visibility = _providerPanel == ProviderPanel.Hub ? Visibility.Visible : Visibility.Collapsed;

            bool localtsPanel = _providerPanel is ProviderPanel.LocaltsKey or ProviderPanel.LocaltsOverview
                or ProviderPanel.LocaltsBuy or ProviderPanel.LocaltsOrders;
            LocaltsPanel.Visibility = localtsPanel ? Visibility.Visible : Visibility.Collapsed;
            LocaltsKeyPanel.Visibility = _providerPanel == ProviderPanel.LocaltsKey ? Visibility.Visible : Visibility.Collapsed;
            LocaltsOverviewPanel.Visibility = _providerPanel == ProviderPanel.LocaltsOverview ? Visibility.Visible : Visibility.Collapsed;
            LocaltsBuyPanel.Visibility = _providerPanel == ProviderPanel.LocaltsBuy ? Visibility.Visible : Visibility.Collapsed;
            LocaltsOrdersPanel.Visibility = _providerPanel == ProviderPanel.LocaltsOrders ? Visibility.Visible : Visibility.Collapsed;

            bool ravePanel = _providerPanel is ProviderPanel.RaveAltsKey or ProviderPanel.RaveAltsOverview
                or ProviderPanel.RaveAltsBuy or ProviderPanel.RaveAltsDelivery or ProviderPanel.RaveAltsHistory
                or ProviderPanel.RaveAltsAccountData;
            RaveAltsPanel.Visibility = ravePanel ? Visibility.Visible : Visibility.Collapsed;
            RaveAltsKeyPanel.Visibility = _providerPanel == ProviderPanel.RaveAltsKey ? Visibility.Visible : Visibility.Collapsed;
            RaveAltsOverviewPanel.Visibility = _providerPanel == ProviderPanel.RaveAltsOverview ? Visibility.Visible : Visibility.Collapsed;
            RaveAltsBuyPanel.Visibility = _providerPanel == ProviderPanel.RaveAltsBuy ? Visibility.Visible : Visibility.Collapsed;
            RaveAltsDeliveryPanel.Visibility = _providerPanel == ProviderPanel.RaveAltsDelivery ? Visibility.Visible : Visibility.Collapsed;
            RaveAltsHistoryPanel.Visibility = _providerPanel == ProviderPanel.RaveAltsHistory ? Visibility.Visible : Visibility.Collapsed;
            RaveAltsDataPanel.Visibility = _providerPanel == ProviderPanel.RaveAltsAccountData ? Visibility.Visible : Visibility.Collapsed;

            UpdateLocaltsUi();
            UpdateRaveAltsUi();
        }
        finally
        {
            _updatingProviderUi = false;
        }
    }

    // ---------------------------------------------------------------------
    // Localts
    // ---------------------------------------------------------------------

    private LocaltsProduct? SelectedLocaltsProduct =>
        _localtsProducts.Count > 0 && _localtsSelectedProductIndex >= 0 && _localtsSelectedProductIndex < _localtsProducts.Count
            ? _localtsProducts[_localtsSelectedProductIndex]
            : null;

    private List<string> GetLocaltsImportableAccounts()
    {
        var combined = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string payload in _localtsPackagedAccounts.Concat(_localtsDeferredDeliveries))
        {
            if (!string.IsNullOrWhiteSpace(payload) && seen.Add(payload))
                combined.Add(payload);
        }
        return combined;
    }

    private bool CanPurchaseLocalts()
    {
        LocaltsProduct? product = SelectedLocaltsProduct;
        if (product == null || _localtsUser == null)
            return false;
        if (_localtsPurchaseQty < 1)
            return false;
        if (product.Stock >= 0 && product.Stock < _localtsPurchaseQty)
            return false;
        long total = (long)product.PriceInCredits * _localtsPurchaseQty;
        return _localtsUser.Balance >= total;
    }

    private void ClampLocaltsSelection()
    {
        if (_localtsProducts.Count == 0)
        {
            _localtsSelectedProductIndex = 0;
            _localtsPurchaseQty = 1;
            return;
        }
        if (_localtsSelectedProductIndex < 0 || _localtsSelectedProductIndex >= _localtsProducts.Count)
            _localtsSelectedProductIndex = 0;
        LocaltsProduct product = _localtsProducts[_localtsSelectedProductIndex];
        if (product.Stock == 0)
            _localtsPurchaseQty = 1;
        else if (product.Stock > 0 && _localtsPurchaseQty > product.Stock)
            _localtsPurchaseQty = product.Stock;
        if (_localtsPurchaseQty < 1)
            _localtsPurchaseQty = 1;
    }

    private void UpdateLocaltsUi()
    {
        bool busy = _providerOperationBusy || ViewModel.IsBusy;
        _localtsStatus = _localtsStatus ?? ProviderStatus.Empty;
        LocaltsKeyStatusText.Text = _localtsStatus.Describe();

        string userInfo = _localtsUser == null
            ? ""
            : $"{_localtsUser.Username} | {_localtsUser.Balance} credits (${(_localtsUser.Balance / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)})";
        LocaltsUserText.Text = userInfo;
        LocaltsStatusText.Text = _localtsStatus.Describe();

        int importableCount = GetLocaltsImportableAccounts().Count;
        LocaltsImportButton.Content = $"Import Accounts ({importableCount})";
        LocaltsImportButton.IsEnabled = !busy && !_localtsLoading && !_localtsPurchasing && importableCount > 0;

        LocaltsBuyUserText.Text = _localtsUser == null
            ? ""
            : $"Connected as {_localtsUser.Username} ({_localtsUser.Balance} credits)";
        LocaltsProduct? product = SelectedLocaltsProduct;
        if (product == null)
        {
            LocaltsProductInfoText.Text = _localtsLoading ? "Loading Localts products..." : "No products available currently.";
            LocaltsProductDetailsText.Text = "";
            LocaltsBuyQtyText.Text = "";
            LocaltsBuyTotalText.Text = "";
        }
        else
        {
            string stockStr = product.Stock >= 0 ? product.Stock.ToString() : "∞";
            LocaltsProductInfoText.Text = $"{product.Name} ({_localtsSelectedProductIndex + 1}/{_localtsProducts.Count})";
            var details = new List<string>();
            details.Add($"{product.PriceInCredits} credits ({stockStr} in stock)");
            if (!string.IsNullOrWhiteSpace(product.Description))
                details.Add(product.Description);
            if (!string.IsNullOrWhiteSpace(product.Category) || !string.IsNullOrWhiteSpace(product.Type))
                details.Add($"Category: {(string.IsNullOrWhiteSpace(product.Category) ? "—" : product.Category)} · Type: {product.Type}");
            if (product.Tags.Count > 0)
                details.Add("Tags: " + string.Join(", ", product.Tags));
            if (product.QuantityDiscounts.Count > 0)
                details.Add("Quantity discounts: " + string.Join(", ", product.QuantityDiscounts.Select(kv => $"{kv.Key}x {kv.Value}%")));
            LocaltsProductDetailsText.Text = string.Join("\n", details);
            long total = (long)product.PriceInCredits * _localtsPurchaseQty;
            LocaltsBuyQtyText.Text = $"Qty: {_localtsPurchaseQty}";
            LocaltsBuyTotalText.Text = $"Total: {total} credits (Balance: {(_localtsUser != null ? _localtsUser.Balance.ToString() : "---")})";
        }
        LocaltsBuyStatusText.Text = _localtsStatus.Describe();
        LocaltsBuyConfirmButton.IsEnabled = !busy && !_localtsLoading && !_localtsPurchasing && CanPurchaseLocalts();
        LocaltsProductPrevButton.IsEnabled = !busy && !_localtsLoading && !_localtsPurchasing && _localtsProducts.Count > 1;
        LocaltsProductNextButton.IsEnabled = !busy && !_localtsLoading && !_localtsPurchasing && _localtsProducts.Count > 1;

        LocaltsOrderCombo.IsEnabled = !busy && !_localtsLoading;
        LocaltsOrdersStatusText.Text = _localtsOrdersStatus.Describe();
        LocaltsOrderDetailsText.Text = BuildLocaltsOrderDetailsText(_localtsSelectedOrder);
        LocaltsOrderImportButton.IsEnabled = !busy && !_localtsLoading
            && _localtsSelectedOrder != null && LocaltsClient.ExtractOrderAccounts(_localtsSelectedOrder).Count > 0;
        LocaltsRequestReplaceButton.IsEnabled = !busy && !_localtsLoading && _localtsSelectedOrder != null;
        LocaltsReplaceStatusText.Text = _localtsReplaceStatus.Describe();
        LocaltsReplaceFilesText.Text = _localtsReplacementFiles.Count == 0
            ? "No proof files attached."
            : $"Proof files ({_localtsReplacementFiles.Count}): {string.Join(", ", _localtsReplacementFiles.Select(Path.GetFileName))}";
        LocaltsOpenReplacementButton.Visibility = TryBuildSafeLocaltsUrl(_localtsReplacementRedirect, out _)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private static string BuildLocaltsOrderDetailsText(LocaltsOrder? order)
    {
        if (order == null)
            return "Select an order to load details and request a replacement.";
        var lines = new List<string>
        {
            $"Order: {order.OrderId}",
            $"Packaging status: {order.Status} · Order status: {order.OrderStatus}"
        };
        if (!string.IsNullOrWhiteSpace(order.ProductName))
            lines.Add($"Product: {order.ProductName}");
        if (order.RefundedCredits != null || order.RefundedItems != null)
            lines.Add($"Refunded: {order.RefundedCredits ?? 0} credits · {order.RefundedItems ?? 0} item(s)");
        if (order.Replacement != null)
            lines.Add($"Replacement: {order.Replacement.Id} · {order.Replacement.Status} · {order.Replacement.Items} item(s)");
        int importable = LocaltsClient.ExtractOrderAccounts(order).Count;
        lines.Add($"Items: {order.Items.Count} · Importable accounts: {importable}");
        return string.Join("\n", lines);
    }

    private static string FormatLocaltsOrderSummary(LocaltsOrderSummary summary)
    {
        string timestamp = "";
        if (summary.Timestamp > 0)
        {
            try
            {
                timestamp = " · " + DateTimeOffset.FromUnixTimeMilliseconds(summary.Timestamp).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            }
            catch
            {
                // Ignore out-of-range timestamps.
            }
        }
        return $"{summary.ProductType} · {summary.Id}{timestamp}";
    }

    private void SyncLocaltsOrderCombo()
    {
        _updatingProviderUi = true;
        try
        {
            LocaltsOrderCombo.ItemsSource = _localtsOrders.Select(FormatLocaltsOrderSummary).ToList();
            LocaltsOrderCombo.SelectedIndex = _localtsSelectedOrderIndex >= 0 && _localtsSelectedOrderIndex < _localtsOrders.Count
                ? _localtsSelectedOrderIndex
                : -1;
        }
        finally
        {
            _updatingProviderUi = false;
        }
    }

    private async void ProviderOpenLocalts_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
            return;
        if (!HasLocaltsKey())
        {
            _localtsStatus = ProviderStatus.Empty;
            ShowProviderPanel(ProviderPanel.LocaltsKey);
            return;
        }
        ShowProviderPanel(ProviderPanel.LocaltsOverview);
        if (_localtsUser == null && !_localtsLoading)
            await RunProviderOperationAsync(RefreshLocaltsDataAsync);
    }

    private async void LocaltsSaveKey_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
        {
            _updatingProviderUi = true;
            try { LocaltsOrderCombo.SelectedIndex = _localtsSelectedOrderIndex; }
            finally { _updatingProviderUi = false; }
            return;
        }
        string key = (LocaltsKeyBox.Password ?? "").Trim();
        if (key.Length == 0)
        {
            _localtsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Error, "ias.error.localts.missingKey");
            UpdateProviderUi();
            return;
        }
        string old = _settings.LocaltsApiKey;
        _settings.LocaltsApiKey = key;
        if (!SaveSettings())
        {
            _settings.LocaltsApiKey = old;
            return;
        }
        _localtsUser = null;
        _localtsProducts.Clear();
        _localtsSelectedProductIndex = 0;
        _localtsPurchaseQty = 1;
        if (!string.Equals(old, key, StringComparison.Ordinal))
            _localtsDeferredDeliveries.Clear();
        _localtsOrdersStatus = ProviderStatus.Empty;
        _localtsPackagedAccounts.Clear();
        _localtsPackagedOrdersCount = 0;
        _localtsOrders.Clear();
        SetLocaltsOrder(null);
        _localtsSelectedOrderIndex = -1;
        SyncLocaltsOrderCombo();
        _localtsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Info, "ias.localts.connecting");
        ShowProviderPanel(ProviderPanel.LocaltsOverview);
        await RunProviderOperationAsync(RefreshLocaltsDataAsync);
    }

    private void LocaltsEditKey_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
            return;
        _localtsStatus = ProviderStatus.Empty;
        ShowProviderPanel(ProviderPanel.LocaltsKey);
    }

    private void LocaltsOpenKeyPage_Click(object sender, RoutedEventArgs e) =>
        OpenExternalUrl("https://localts.store/user/settings#api-keys");

    private void LocaltsOpenStore_Click(object sender, RoutedEventArgs e) =>
        OpenExternalUrl("https://localts.store/store");

    private async void LocaltsRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
        {
            _updatingProviderUi = true;
            try { LocaltsOrderCombo.SelectedIndex = _localtsSelectedOrderIndex; }
            finally { _updatingProviderUi = false; }
            return;
        }
        if (!HasLocaltsKey())
        {
            _localtsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Error, "ias.error.localts.missingKey");
            UpdateProviderUi();
            return;
        }
        await RunProviderOperationAsync(RefreshLocaltsDataAsync);
    }

    private async void LocaltsOpenBuy_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _localtsLoading || _localtsPurchasing)
            return;
        _localtsPurchaseQty = 1;
        ShowProviderPanel(ProviderPanel.LocaltsBuy);
        await RunProviderOperationAsync(() => FetchLocaltsProductsAsync(false));
    }

    private void LocaltsBackToOverview_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
            return;
        ShowProviderPanel(ProviderPanel.LocaltsOverview);
    }

    private async void LocaltsRefreshProducts_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _localtsLoading || _localtsPurchasing)
            return;
        await RunProviderOperationAsync(() => FetchLocaltsProductsAsync(false));
    }

    private void LocaltsProductPrev_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _localtsProducts.Count == 0)
            return;
        _localtsSelectedProductIndex = (_localtsSelectedProductIndex - 1 + _localtsProducts.Count) % _localtsProducts.Count;
        _localtsPurchaseQty = 1;
        UpdateProviderUi();
    }

    private void LocaltsProductNext_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _localtsProducts.Count == 0)
            return;
        _localtsSelectedProductIndex = (_localtsSelectedProductIndex + 1) % _localtsProducts.Count;
        _localtsPurchaseQty = 1;
        UpdateProviderUi();
    }

    private void LocaltsQtyDec_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
            return;
        if (_localtsPurchaseQty > 1)
        {
            _localtsPurchaseQty--;
            UpdateProviderUi();
        }
    }

    private void LocaltsQtyInc_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
            return;
        LocaltsProduct? product = SelectedLocaltsProduct;
        if (product == null)
            return;
        if (product.Stock < 0 || _localtsPurchaseQty < product.Stock)
        {
            _localtsPurchaseQty++;
            UpdateProviderUi();
        }
    }

    private async void LocaltsBuyConfirm_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _localtsLoading || _localtsPurchasing || !CanPurchaseLocalts())
            return;
        LocaltsProduct? product = SelectedLocaltsProduct;
        if (product == null || _localtsUser == null)
            return;
        string productId = product.Id;
        int qty = _localtsPurchaseQty;
        long total = (long)product.PriceInCredits * qty;
        long balance = _localtsUser.Balance;
        var dialog = new ContentDialog
        {
            XamlRoot = RootLayout.XamlRoot,
            Title = "Confirm Localts purchase",
            Content = $"Buy {qty} x {product.Name} for {total} credits? Your balance is {balance} credits. This spends store credits and cannot be undone.",
            PrimaryButtonText = "Confirm purchase",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await TryShowDialogAsync(dialog) != ContentDialogResult.Primary)
            return;
        await RunProviderOperationAsync(() => ExecuteLocaltsPurchaseAsync(productId, qty));
    }

    private async Task RefreshLocaltsDataAsync()
    {
        if (_localtsLoading || _localtsPurchasing)
            return;
        if (!HasLocaltsKey())
        {
            _localtsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Error, "ias.error.localts.missingKey");
            UpdateProviderUi();
            return;
        }
        _localtsLoading = true;
        _localtsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Info, "ias.localts.loading");
        UpdateProviderUi();
        string key = _settings.LocaltsApiKey;
        try
        {
            using var client = CreateLocaltsClient(key);
            LocaltsMe me = await client.GetMeAsync(_lifetime.Token);
            List<LocaltsProduct> products = await client.GetProductsAsync(_lifetime.Token);
            List<LocaltsOrderSummary> orders = await client.ListAllOrdersAsync(_lifetime.Token);
            var accounts = new List<string>();
            int packagedOrders = 0;
            int skippedOrders = 0;
            foreach (LocaltsOrderSummary summary in orders)
            {
                _lifetime.Token.ThrowIfCancellationRequested();
                try
                {
                    LocaltsOrder order = await client.GetOrderAsync(summary.Id, _lifetime.Token);
                    if (order.HasPackagedItems)
                    {
                        List<string> extracted = LocaltsClient.ExtractOrderAccounts(order);
                        if (extracted.Count > 0)
                        {
                            accounts.AddRange(extracted);
                            packagedOrders++;
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    skippedOrders++;
                    Log($"Unable to load Localts order {summary.Id}: {TranslateStatus(ex).Describe()}");
                }
            }
            _localtsUser = me;
            _localtsProducts.Clear();
            _localtsProducts.AddRange(products);
            _localtsPackagedAccounts.Clear();
            _localtsPackagedAccounts.AddRange(accounts);
            _localtsPackagedOrdersCount = packagedOrders;
            _localtsOrders.Clear();
            _localtsOrders.AddRange(orders);
            SetLocaltsOrder(null);
            _localtsSelectedOrderIndex = -1;
            _localtsOrdersStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Success,
                orders.Count == 0 ? "No Localts orders found for this API key." : $"Loaded {orders.Count} order(s).");
            ClampLocaltsSelection();
            SyncLocaltsOrderCombo();
            _localtsStatus = skippedOrders > 0
                ? ProviderStatus.Translatable(ProviderStatus.Tone.Info, "ias.localts.ready.partial",
                    _localtsPackagedAccounts.Count, _localtsPackagedOrdersCount, skippedOrders)
                : ProviderStatus.Translatable(ProviderStatus.Tone.Success, "ias.localts.ready",
                    _localtsPackagedAccounts.Count, _localtsPackagedOrdersCount);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _localtsStatus = TranslateStatus(ex);
            Log($"Failed to refresh Localts data: {_localtsStatus.Describe()}");
        }
        finally
        {
            _localtsLoading = false;
            UpdateProviderUi();
        }
    }

    private async Task FetchLocaltsProductsAsync(bool preserveStatus)
    {
        if (_localtsLoading || _localtsPurchasing)
            return;
        _localtsLoading = true;
        if (!preserveStatus)
            _localtsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Info, "ias.localts.loading");
        UpdateProviderUi();
        string key = _settings.LocaltsApiKey;
        try
        {
            using var client = CreateLocaltsClient(key);
            List<LocaltsProduct> products = await client.GetProductsAsync(_lifetime.Token);
            LocaltsMe? updatedMe = null;
            try
            {
                updatedMe = await client.GetMeAsync(_lifetime.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Balance refresh is optional here.
            }
            _localtsProducts.Clear();
            _localtsProducts.AddRange(products);
            if (updatedMe != null)
                _localtsUser = updatedMe;
            ClampLocaltsSelection();
            if (!preserveStatus)
                _localtsStatus = ProviderStatus.Empty;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ProviderStatus status = TranslateStatus(ex);
            Log($"Failed to refresh Localts products: {status.Describe()}");
            if (!preserveStatus)
                _localtsStatus = status;
        }
        finally
        {
            _localtsLoading = false;
            UpdateProviderUi();
        }
    }

    private async Task ExecuteLocaltsPurchaseAsync(string productId, int qty)
    {
        if (_localtsPurchasing || string.IsNullOrWhiteSpace(productId) || qty < 1)
            return;
        _localtsPurchasing = true;
        _localtsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Info, "ias.localts.buy.purchasing");
        UpdateProviderUi();
        LocaltsPurchaseResult? purchaseResult = null;
        try
        {
            using var client = CreateLocaltsClient(_settings.LocaltsApiKey);
            purchaseResult = await client.PurchaseAsync(productId, qty, _lifetime.Token);
            LocaltsOrder order = await client.GetOrderAsync(purchaseResult.OrderId, _lifetime.Token);
            List<string> rawAccounts = LocaltsClient.ExtractOrderAccounts(order);
            LocaltsMe? updatedMe = null;
            try
            {
                updatedMe = await client.GetMeAsync(_lifetime.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Keep the purchase result even if balance refresh fails.
            }
            if (updatedMe != null)
                _localtsUser = updatedMe;
            _localtsPurchasing = false;
            if (rawAccounts.Count > 0)
            {
                _localtsDeferredDeliveries.AddRange(rawAccounts.Where(a => !_localtsDeferredDeliveries.Contains(a)));
                _localtsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Success,
                    "ias.localts.buy.success", rawAccounts.Count);
                UpdateProviderUi();
                ProviderImportOutcome? outcome = await OfferImportPayloadsAsync(rawAccounts, "Localts");
                if (outcome != null)
                {
                    RemoveDeferred(_localtsDeferredDeliveries, outcome.SucceededPayloads);
                    _localtsStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Success,
                        $"Purchased {rawAccounts.Count} account(s); imported {outcome.Imported}.");
                }
                ShowProviderPanel(ProviderPanel.LocaltsOverview);
                UpdateProviderUi();
                return;
            }
            _localtsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Warning, "ias.localts.buy.pending");
            UpdateProviderUi();
            await FetchLocaltsProductsAsync(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ProviderStatus status = TranslateStatus(ex);
            Log($"Localts purchase failed: {status.Describe()}");
            _localtsPurchasing = false;
            if (purchaseResult != null && !string.IsNullOrEmpty(purchaseResult.OrderId))
            {
                _localtsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Warning,
                    "ias.localts.buy.deliveryFailed", purchaseResult.OrderId, status.Describe());
            }
            else
            {
                _localtsStatus = status;
            }
            UpdateProviderUi();
            if (!_isShuttingDown && !_lifetime.IsCancellationRequested)
                await FetchLocaltsProductsAsync(true);
        }
        finally
        {
            _localtsPurchasing = false;
            UpdateProviderUi();
        }
    }

    private async void LocaltsImportAccounts_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _localtsLoading || _localtsPurchasing)
            return;
        List<string> payloads = GetLocaltsImportableAccounts();
        if (payloads.Count == 0)
            return;
        await RunProviderOperationAsync(async () =>
        {
            ProviderImportOutcome outcome = await ImportProviderPayloadsCoreAsync(payloads, "Localts");
            RemoveDeferred(_localtsDeferredDeliveries, outcome.SucceededPayloads);
            UpdateProviderUi();
        });
    }

    private void LocaltsOpenOrders_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
            return;
        ShowProviderPanel(ProviderPanel.LocaltsOrders);
        UpdateProviderUi();
    }

    private async void LocaltsLoadOrders_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _localtsLoading || _localtsPurchasing)
            return;
        await RunProviderOperationAsync(LoadLocaltsOrdersCoreAsync);
    }

    private async Task LoadLocaltsOrdersCoreAsync()
    {
        if (!HasLocaltsKey())
        {
            _localtsOrdersStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Error, "ias.error.localts.missingKey");
            UpdateProviderUi();
            return;
        }
        _localtsLoading = true;
        _localtsOrdersStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Info, "ias.localts.loading");
        UpdateProviderUi();
        try
        {
            using var client = CreateLocaltsClient(_settings.LocaltsApiKey);
            List<LocaltsOrderSummary> orders = await client.ListAllOrdersAsync(_lifetime.Token);
            _localtsOrders.Clear();
            _localtsOrders.AddRange(orders);
            SetLocaltsOrder(null);
            _localtsSelectedOrderIndex = -1;
            _localtsOrdersStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Success,
                orders.Count == 0 ? "No Localts orders found for this API key." : $"Loaded {orders.Count} order(s).");
            SyncLocaltsOrderCombo();
            UpdateProviderUi();
            if (orders.Count > 0)
                await LoadLocaltsOrderDetailsCoreAsync(0, fromCombo: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _localtsOrdersStatus = TranslateStatus(ex);
            Log($"Failed to load Localts orders: {_localtsOrdersStatus.Describe()}");
        }
        finally
        {
            _localtsLoading = false;
            UpdateProviderUi();
        }
    }

    private async void LocaltsOrderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingProviderUi)
            return;
        int index = LocaltsOrderCombo.SelectedIndex;
        if (index < 0 || index >= _localtsOrders.Count)
            return;
        if (_providerOperationBusy || ViewModel.IsBusy)
        {
            _updatingProviderUi = true;
            try { LocaltsOrderCombo.SelectedIndex = _localtsSelectedOrderIndex; }
            finally { _updatingProviderUi = false; }
            return;
        }
        await RunProviderOperationAsync(async () =>
        {
            _localtsLoading = true;
            try
            {
                await LoadLocaltsOrderDetailsCoreAsync(index, fromCombo: false);
            }
            finally
            {
                _localtsLoading = false;
                UpdateProviderUi();
            }
        });
    }

    private void SetLocaltsOrder(LocaltsOrder? order)
    {
        _localtsSelectedOrder = order;
        _localtsReplacementRedirect = null;
        _localtsReplaceStatus = ProviderStatus.Empty;
        ClearLocaltsReplacementDraft();
    }

    private void ClearLocaltsReplacementDraft()
    {
        _localtsReplacementFiles.Clear();
        LocaltsReplaceDetailsBox.Text = "";
        LocaltsReplaceIssueBox.Text = "";
        LocaltsReplaceAmountBox.Text = _localtsSelectedOrder is { } order
            ? Math.Max(1, order.Items.Count).ToString() : "";
    }

    private async Task LoadLocaltsOrderDetailsCoreAsync(int index, bool fromCombo)
    {
        if (index < 0 || index >= _localtsOrders.Count)
            return;
        LocaltsOrderSummary summary = _localtsOrders[index];
        SetLocaltsOrder(null);
        _localtsSelectedOrderIndex = index;
        if (fromCombo)
        {
            _updatingProviderUi = true;
            try { LocaltsOrderCombo.SelectedIndex = index; }
            finally { _updatingProviderUi = false; }
        }
        _localtsOrdersStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Info, $"Loading order {summary.Id}...");
        UpdateProviderUi();
        try
        {
            using var client = CreateLocaltsClient(_settings.LocaltsApiKey);
            LocaltsOrder order = await client.GetOrderAsync(summary.Id, _lifetime.Token);
            SetLocaltsOrder(order);
            _localtsOrdersStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Success, $"Loaded order {order.OrderId}.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _localtsOrdersStatus = TranslateStatus(ex);
            Log($"Failed to load Localts order {summary.Id}: {_localtsOrdersStatus.Describe()}");
        }
        UpdateProviderUi();
    }

    private async void LocaltsImportSelectedOrder_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _localtsLoading || _localtsPurchasing)
            return;
        LocaltsOrder? order = _localtsSelectedOrder;
        if (order == null)
            return;
        List<string> payloads = LocaltsClient.ExtractOrderAccounts(order);
        if (payloads.Count == 0)
        {
            _localtsOrdersStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Warning,
                "Selected order has no packaged accounts.");
            UpdateProviderUi();
            return;
        }
        await RunProviderOperationAsync(async () =>
        {
            await ImportProviderPayloadsCoreAsync(payloads, $"Localts order {order.OrderId}");
        });
    }

    private async void LocaltsAddProofFiles_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _localtsLoading || _localtsPurchasing
            || _localtsSelectedOrder is not { } order)
            return;
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                ViewMode = PickerViewMode.List
            };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var files = await picker.PickMultipleFilesAsync();
            if (_providerOperationBusy || ViewModel.IsBusy || !ReferenceEquals(order, _localtsSelectedOrder))
                return;
            foreach (StorageFile file in files)
            {
                if (!_localtsReplacementFiles.Contains(file.Path, StringComparer.OrdinalIgnoreCase))
                    _localtsReplacementFiles.Add(file.Path);
            }
            UpdateProviderUi();
        }
        catch (Exception ex)
        {
            Log($"Proof file picker failed: {ex.Message}");
            ShowNotice("Unable to pick files", ex.Message, InfoBarSeverity.Warning);
        }
    }

    private void LocaltsClearProofFiles_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _localtsLoading || _localtsPurchasing)
            return;
        _localtsReplacementFiles.Clear();
        UpdateProviderUi();
    }

    private async void LocaltsRequestReplacement_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _localtsLoading || _localtsPurchasing)
            return;
        LocaltsOrder? order = _localtsSelectedOrder;
        if (order == null)
        {
            _localtsReplaceStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Warning,
                "Load and select an order first.");
            UpdateProviderUi();
            return;
        }
        string details = (LocaltsReplaceDetailsBox.Text ?? "").Trim();
        string issue = (LocaltsReplaceIssueBox.Text ?? "").Trim();
        if (details.Length == 0 || details.Length > 1000)
        {
            _localtsReplaceStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Error,
                "Details are required and must be at most 1000 characters.");
            UpdateProviderUi();
            return;
        }
        if (issue.Length > 100)
        {
            _localtsReplaceStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Error,
                "Issue label must be at most 100 characters.");
            UpdateProviderUi();
            return;
        }
        int maxAmount = Math.Max(1, order.Items.Count);
        if (!int.TryParse((LocaltsReplaceAmountBox.Text ?? "").Trim(), out int amount)
            || amount < 1 || amount > maxAmount)
        {
            _localtsReplaceStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Error,
                $"Amount must be between 1 and {maxAmount}.");
            UpdateProviderUi();
            return;
        }
        if (_localtsReplacementFiles.Count > 10)
        {
            _localtsReplaceStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Error,
                "Attach at most 10 proof files.");
            UpdateProviderUi();
            return;
        }
        foreach (string file in _localtsReplacementFiles)
        {
            try
            {
                var info = new FileInfo(file);
                if (!info.Exists)
                {
                    _localtsReplaceStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Error,
                        $"Proof file no longer exists: {Path.GetFileName(file)}. Remove or re-attach it.");
                    UpdateProviderUi();
                    return;
                }
                if (info.Length > 20L * 1024 * 1024)
                {
                    _localtsReplaceStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Error,
                        "Each proof file must be at most 20 MB.");
                    UpdateProviderUi();
                    return;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _localtsReplaceStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Error,
                    $"Unable to access proof file: {Path.GetFileName(file)}.");
                UpdateProviderUi();
                return;
            }
        }
        string[] filesCopy = _localtsReplacementFiles.ToArray();
        await RunProviderOperationAsync(async () =>
        {
            _localtsReplaceStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Info,
                "Sending replacement request...");
            UpdateProviderUi();
            try
            {
                using var client = CreateLocaltsClient(_settings.LocaltsApiKey);
                LocaltsReplacementResult result = await client.RequestReplacementAsync(
                    order.OrderId, details, amount, issue.Length == 0 ? null : issue, filesCopy, _lifetime.Token);
                ClearLocaltsReplacementDraft();
                _localtsReplacementRedirect = TryBuildSafeLocaltsUrl(result.Redirect, out string safeRedirect)
                    ? safeRedirect : null;
                string suffix = _localtsReplacementRedirect == null
                    ? ""
                    : " Follow it on the Localts website.";
                _localtsReplaceStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Success,
                    $"Replacement {result.ReplacementId} opened.{suffix}");
                Log($"Localts replacement {result.ReplacementId} opened for order {order.OrderId}.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _localtsReplaceStatus = TranslateStatus(ex);
                Log($"Localts replacement request failed: {_localtsReplaceStatus.Describe()}");
            }
        });
    }

    private void LocaltsOpenReplacementPage_Click(object sender, RoutedEventArgs e)
    {
        if (!TryBuildSafeLocaltsUrl(_localtsReplacementRedirect, out string safeUrl))
            return;
        OpenExternalUrl(safeUrl);
    }

    // ---------------------------------------------------------------------
    // RaveAlts
    // ---------------------------------------------------------------------

    private RaveAltsStockItem? SelectedRaveAltsStockItem =>
        _raveAltsStockItems.Count > 0 && _raveAltsSelectedTypeIndex >= 0 && _raveAltsSelectedTypeIndex < _raveAltsStockItems.Count
            ? _raveAltsStockItems[_raveAltsSelectedTypeIndex]
            : null;

    private RaveAltsHistoryEntry? CurrentRaveAltsHistoryEntry =>
        _raveAltsHistory.Count > 0 && _raveAltsSelectedHistoryIndex >= 0 && _raveAltsSelectedHistoryIndex < _raveAltsHistory.Count
            ? _raveAltsHistory[_raveAltsSelectedHistoryIndex]
            : null;

    private bool HasPendingRaveAltsValidation => _raveAltsHasPendingValidation;

    private int MaxRaveAltsPurchasableQty()
    {
        RaveAltsStockItem? item = SelectedRaveAltsStockItem;
        if (item == null || item.Count <= 0)
            return 1;
        return Math.Min(RaveAltsClient.MaxPurchaseAmount, item.Count);
    }

    private bool CanPurchaseRaveAlts()
    {
        if (HasPendingRaveAltsValidation || !HasRaveAltsKey())
            return false;
        RaveAltsStockItem? item = SelectedRaveAltsStockItem;
        if (item == null)
            return false;
        return item.Count >= _raveAltsPurchaseQty
            && _raveAltsPurchaseQty >= 1
            && _raveAltsPurchaseQty <= RaveAltsClient.MaxPurchaseAmount;
    }

    private void ClampRaveAltsStockSelection()
    {
        if (_raveAltsStockItems.Count == 0)
        {
            _raveAltsSelectedTypeIndex = 0;
            _raveAltsPurchaseQty = 1;
            return;
        }
        if (_raveAltsSelectedTypeIndex < 0 || _raveAltsSelectedTypeIndex >= _raveAltsStockItems.Count)
            _raveAltsSelectedTypeIndex = 0;
        int maxQty = MaxRaveAltsPurchasableQty();
        if (_raveAltsPurchaseQty > maxQty)
            _raveAltsPurchaseQty = maxQty;
        if (_raveAltsPurchaseQty < 1)
            _raveAltsPurchaseQty = 1;
    }

    private void ClampRaveAltsHistorySelection()
    {
        if (_raveAltsHistory.Count == 0)
        {
            _raveAltsSelectedHistoryIndex = 0;
            return;
        }
        if (_raveAltsSelectedHistoryIndex < 0 || _raveAltsSelectedHistoryIndex >= _raveAltsHistory.Count)
            _raveAltsSelectedHistoryIndex = 0;
    }

    private List<string> CollectRaveAltsImportablePayloads()
    {
        var unique = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(IEnumerable<string> payloads)
        {
            foreach (string payload in payloads)
            {
                if (!string.IsNullOrWhiteSpace(payload) && seen.Add(payload))
                    unique.Add(payload);
            }
        }
        if (_raveAltsLastPurchase != null && !_raveAltsLastPurchase.IsRefunded)
            Add(_raveAltsLastPurchase.ImportablePayloads());
        foreach (RaveAltsHistoryEntry entry in _raveAltsHistory)
            Add(entry.ImportablePayloads());
        Add(_raveAltsDeferredDeliveries);
        return unique;
    }

    private List<string> CollectRaveAltsEmails()
    {
        var unique = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(IEnumerable<string> emails)
        {
            foreach (string email in emails)
            {
                if (!string.IsNullOrWhiteSpace(email) && seen.Add(email))
                    unique.Add(email);
            }
        }
        if (_raveAltsLastPurchase != null)
            Add(_raveAltsLastPurchase.Emails());
        foreach (RaveAltsHistoryEntry entry in _raveAltsHistory)
            Add(entry.Emails());
        return unique;
    }

    private int TotalRaveAltsDataPages()
    {
        if (_raveAltsAccountDataLines.Count == 0)
            return 1;
        return (_raveAltsAccountDataLines.Count + 4) / 5;
    }

    private void UpdateRaveAltsUi()
    {
        bool busy = _providerOperationBusy || ViewModel.IsBusy;
        RaveAltsKeyStatusText.Text = _raveAltsStatus.Describe();

        RaveAltsCreditsText.Text = _raveAltsKeyInfo != null
            ? ProviderStatus.Translatable(ProviderStatus.Tone.Success, "ias.ravealts.credits",
                _raveAltsKeyInfo.FormattedCredits()).Describe()
            : HasRaveAltsKey() ? "RaveAlts API key configured" : "RaveAlts API key not configured";
        RaveAltsStatusText.Text = _raveAltsStatus.Describe();

        int importableCount = CollectRaveAltsImportablePayloads().Count;
        RaveAltsHistoryButton.Content = $"Purchase History ({_raveAltsHistory.Count})";
        RaveAltsHistoryButton.IsEnabled = !busy && !_raveAltsLoading && !_raveAltsPurchasing;
        RaveAltsImportButton.Content = $"Import ({importableCount})";
        RaveAltsImportButton.IsEnabled = !busy && !_raveAltsLoading && !_raveAltsPurchasing && importableCount > 0;

        RaveAltsBuyHeaderText.Text = _raveAltsKeyInfo != null
            ? $"Available Credits: {_raveAltsKeyInfo.FormattedCredits()}"
            : "Browse-only mode (connect an API key to buy)";
        RaveAltsStockItem? item = SelectedRaveAltsStockItem;
        if (item == null)
        {
            RaveAltsStockItemText.Text = _raveAltsLoading ? "Loading RaveAlts stock..." : "No stock entries returned by RaveAlts.";
            RaveAltsStockDetailText.Text = "";
            RaveAltsBuyQtyText.Text = "";
        }
        else
        {
            RaveAltsStockItemText.Text = $"{item.DisplayName} ({_raveAltsSelectedTypeIndex + 1}/{_raveAltsStockItems.Count})";
            RaveAltsStockDetailText.Text = ProviderStatus.Translatable(ProviderStatus.Tone.Info,
                "ias.ravealts.buy.stockLine", item.Type, item.Count).Describe();
            RaveAltsBuyQtyText.Text = $"Qty: {_raveAltsPurchaseQty} (max {RaveAltsClient.MaxPurchaseAmount})";
        }
        RaveAltsBuyStatusText.Text = _raveAltsStatus.Describe();
        RaveAltsPollingNoteText.Visibility = _raveAltsPollingValidation ? Visibility.Visible : Visibility.Collapsed;
        RaveAltsBuyConfirmButton.Visibility = HasPendingRaveAltsValidation ? Visibility.Collapsed : Visibility.Visible;
        RaveAltsBuyConfirmButton.IsEnabled = !busy && !_raveAltsLoading && !_raveAltsPurchasing && CanPurchaseRaveAlts();
        RaveAltsCheckStatusButton.Visibility = HasPendingRaveAltsValidation ? Visibility.Visible : Visibility.Collapsed;
        RaveAltsCheckStatusButton.IsEnabled = !busy && !_raveAltsLoading && !_raveAltsPurchasing && HasRaveAltsKey();
        RaveAltsDismissValidationButton.Visibility = HasPendingRaveAltsValidation && !_raveAltsPollingValidation
            ? Visibility.Visible
            : Visibility.Collapsed;
        RaveAltsDismissValidationButton.IsEnabled = !busy && !_raveAltsLoading && !_raveAltsPurchasing;

        if (_raveAltsLastPurchase == null)
        {
            RaveAltsDeliveryHeaderText.Text = "";
            RaveAltsDeliveryCostText.Text = "";
            RaveAltsDeliveryAccountsText.Text = "";
            RaveAltsDeliveryImportButton.Content = "Import (0)";
            RaveAltsDeliveryImportButton.IsEnabled = false;
        }
        else
        {
            RaveAltsPurchaseResult last = _raveAltsLastPurchase;
            RaveAltsDeliveryHeaderText.Text = $"{RaveAltsClient.FormatAccountType(last.AccountType)} — {last.Accounts.Count} account(s) delivered";
            RaveAltsDeliveryCostText.Text = last.Refunded > 0.0
                ? $"Spent: {RaveAltsClient.FormatCredits(last.CreditsRemoved)} · Refunded: {RaveAltsClient.FormatCredits(last.Refunded)} credits"
                : $"Credits spent: {RaveAltsClient.FormatCredits(last.CreditsRemoved)}";
            var accountLines = new List<string>();
            int shown = Math.Min(3, last.Accounts.Count);
            for (int i = 0; i < shown; i++)
            {
                RaveAltsAccount account = last.Accounts[i];
                accountLines.Add($"{i + 1}. {account.SafeLabel()} [{account.FormatName}]");
            }
            if (last.Accounts.Count > shown)
                accountLines.Add($"...and {last.Accounts.Count - shown} more");
            RaveAltsDeliveryAccountsText.Text = string.Join("\n", accountLines);
            int deliveryImportable = last.IsRefunded ? 0 : last.ImportablePayloads().Count;
            RaveAltsDeliveryImportButton.Content = $"Import ({deliveryImportable})";
            RaveAltsDeliveryImportButton.IsEnabled = !busy && !last.IsRefunded && deliveryImportable > 0;
        }
        RaveAltsDeliveryStatusText.Text = _raveAltsStatus.Describe();

        RaveAltsHistoryStatusText.Text = _raveAltsStatus.Describe();
        RaveAltsHistoryEntry? selectedHistory = CurrentRaveAltsHistoryEntry;
        if (_raveAltsLoading)
        {
            RaveAltsHistoryEntryText.Text = "Loading purchase history...";
            RaveAltsHistoryImportButton.Content = "Import (0)";
            RaveAltsHistoryImportButton.IsEnabled = false;
        }
        else if (selectedHistory == null)
        {
            RaveAltsHistoryEntryText.Text = "No recent purchases found for this API key.";
            RaveAltsHistoryImportButton.Content = "Import (0)";
            RaveAltsHistoryImportButton.IsEnabled = false;
        }
        else
        {
            string stats = selectedHistory.Refunded > 0.0
                ? $"{selectedHistory.Accounts.Count} account(s) · {RaveAltsClient.FormatCredits(selectedHistory.CreditsRemoved)} credits ({RaveAltsClient.FormatCredits(selectedHistory.Refunded)} refunded)"
                : $"{selectedHistory.Accounts.Count} account(s) · {RaveAltsClient.FormatCredits(selectedHistory.CreditsRemoved)} credits";
            var lines = new List<string>
            {
                $"#{_raveAltsSelectedHistoryIndex + 1}/{_raveAltsHistory.Count} · {RaveAltsClient.FormatAccountType(selectedHistory.AccountType)}",
                $"Order {(string.IsNullOrEmpty(selectedHistory.OrderId) ? "-" : selectedHistory.OrderId)} · {selectedHistory.Status}",
                stats,
                $"{selectedHistory.ImportablePayloads().Count} importable · {selectedHistory.Emails().Count} email(s)"
            };
            RaveAltsHistoryEntryText.Text = string.Join("\n", lines);
            int historyImportable = selectedHistory.ImportablePayloads().Count;
            RaveAltsHistoryImportButton.Content = $"Import ({historyImportable})";
            RaveAltsHistoryImportButton.IsEnabled = !busy && !_raveAltsLoading && historyImportable > 0;
        }

        bool hasMultiEmails = _raveAltsContextEmails.Count > 1;
        RaveAltsEmailPrevButton.Visibility = hasMultiEmails ? Visibility.Visible : Visibility.Collapsed;
        RaveAltsEmailNextButton.Visibility = hasMultiEmails ? Visibility.Visible : Visibility.Collapsed;
        RaveAltsEmailPrevButton.IsEnabled = !busy && !_raveAltsLoading;
        RaveAltsEmailNextButton.IsEnabled = !busy && !_raveAltsLoading;
        if (_raveAltsAccountDataLines.Count > 0)
        {
            int start = _raveAltsDataPage * 5;
            int end = Math.Min(_raveAltsAccountDataLines.Count, start + 5);
            RaveAltsDataLinesText.Text = string.Join("\n", _raveAltsAccountDataLines.Skip(start).Take(Math.Max(0, end - start)));
            int pages = TotalRaveAltsDataPages();
            RaveAltsDataPageText.Text = pages > 1 ? $"{_raveAltsDataPage + 1}/{pages}" : "";
        }
        else
        {
            RaveAltsDataLinesText.Text = "";
            RaveAltsDataPageText.Text = "";
        }
        RaveAltsDataStatusText.Text = _raveAltsDataStatus.Describe();
    }

    private async void ProviderOpenRaveAlts_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
            return;
        if (!HasRaveAltsKey())
        {
            _raveAltsStatus = ProviderStatus.Empty;
            ShowProviderPanel(ProviderPanel.RaveAltsKey);
            return;
        }
        ShowProviderPanel(ProviderPanel.RaveAltsOverview);
        if (_raveAltsKeyInfo == null && !_raveAltsLoading)
            await RunProviderOperationAsync(RefreshRaveAltsAllAsync);
    }

    private async void RaveAltsSaveKey_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
        {
            _updatingProviderUi = true;
            try { LocaltsOrderCombo.SelectedIndex = _localtsSelectedOrderIndex; }
            finally { _updatingProviderUi = false; }
            return;
        }
        string key = (RaveAltsKeyBox.Password ?? "").Trim();
        if (key.Length == 0)
        {
            _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Error, "ias.error.ravealts.missingKey");
            UpdateProviderUi();
            return;
        }
        string old = _settings.RaveAltsApiKey;
        _settings.RaveAltsApiKey = key;
        if (!SaveSettings())
        {
            _settings.RaveAltsApiKey = old;
            return;
        }
        if (!string.Equals(old, key, StringComparison.Ordinal))
        {
            _raveAltsDeferredDeliveries.Clear();
            _raveAltsHasPendingValidation = false;
            _raveAltsPendingValidationOrderId = null;
            _raveAltsSavedEmailInput = "";
            RaveAltsEmailBox.Text = "";
            PrepareRaveAltsAccountData(null);
            _raveAltsDataReturnPanel = ProviderPanel.RaveAltsOverview;
        }
        _raveAltsStock = null;
        _raveAltsStockItems.Clear();
        _raveAltsSelectedTypeIndex = 0;
        _raveAltsPurchaseQty = 1;
        _raveAltsKeyInfo = null;
        _raveAltsHistory.Clear();
        _raveAltsSelectedHistoryIndex = 0;
        _raveAltsLastPurchase = null;
        StopRaveAltsPolling();
        _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Info, "ias.ravealts.connecting");
        ShowProviderPanel(ProviderPanel.RaveAltsOverview);
        await RunProviderOperationAsync(RefreshRaveAltsAllAsync);
    }

    private void RaveAltsEditKey_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
            return;
        _raveAltsStatus = ProviderStatus.Empty;
        ShowProviderPanel(ProviderPanel.RaveAltsKey);
    }

    private void RaveAltsOpenSettings_Click(object sender, RoutedEventArgs e) =>
        OpenExternalUrl(RaveAltsClient.SettingsUrl);

    private void RaveAltsOpenStore_Click(object sender, RoutedEventArgs e) =>
        OpenExternalUrl(RaveAltsClient.StoreUrl);

    private void RaveAltsOpenDocs_Click(object sender, RoutedEventArgs e) =>
        OpenExternalUrl(RaveAltsClient.DocsUrl);

    private async void RaveAltsBrowseStock_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _raveAltsLoading || _raveAltsPurchasing)
            return;
        _raveAltsPurchaseQty = 1;
        ShowProviderPanel(ProviderPanel.RaveAltsBuy);
        await RunProviderOperationAsync(() => FetchRaveAltsStockAndBalanceAsync(false));
    }

    private async void RaveAltsOpenBuy_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _raveAltsLoading || _raveAltsPurchasing)
            return;
        _raveAltsPurchaseQty = 1;
        ShowProviderPanel(ProviderPanel.RaveAltsBuy);
        await RunProviderOperationAsync(() => FetchRaveAltsStockAndBalanceAsync(false));
    }

    private void RaveAltsBuyBack_Click(object sender, RoutedEventArgs e)
    {
        StopRaveAltsPolling();
        ShowProviderPanel(HasRaveAltsKey() ? ProviderPanel.RaveAltsOverview : ProviderPanel.RaveAltsKey);
        UpdateProviderUi();
    }

    private async void RaveAltsRefreshStock_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _raveAltsLoading || _raveAltsPurchasing)
            return;
        await RunProviderOperationAsync(() => FetchRaveAltsStockAndBalanceAsync(false));
    }

    private async void RaveAltsRefreshAll_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
        {
            _updatingProviderUi = true;
            try { LocaltsOrderCombo.SelectedIndex = _localtsSelectedOrderIndex; }
            finally { _updatingProviderUi = false; }
            return;
        }
        if (!HasRaveAltsKey())
        {
            _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Error, "ias.error.ravealts.missingKey");
            ShowProviderPanel(ProviderPanel.RaveAltsKey);
            return;
        }
        await RunProviderOperationAsync(RefreshRaveAltsAllAsync);
    }

    private void RaveAltsPrevType_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _raveAltsStockItems.Count == 0)
            return;
        _raveAltsSelectedTypeIndex = (_raveAltsSelectedTypeIndex - 1 + _raveAltsStockItems.Count) % _raveAltsStockItems.Count;
        _raveAltsPurchaseQty = 1;
        UpdateProviderUi();
    }

    private void RaveAltsNextType_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _raveAltsStockItems.Count == 0)
            return;
        _raveAltsSelectedTypeIndex = (_raveAltsSelectedTypeIndex + 1) % _raveAltsStockItems.Count;
        _raveAltsPurchaseQty = 1;
        UpdateProviderUi();
    }

    private void RaveAltsQtyDec_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
            return;
        if (_raveAltsPurchaseQty > 1)
        {
            _raveAltsPurchaseQty--;
            UpdateProviderUi();
        }
    }

    private void RaveAltsQtyInc_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
            return;
        if (_raveAltsPurchaseQty < MaxRaveAltsPurchasableQty())
        {
            _raveAltsPurchaseQty++;
            UpdateProviderUi();
        }
    }

    private async void RaveAltsBuyConfirm_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _raveAltsLoading || _raveAltsPurchasing || !CanPurchaseRaveAlts())
            return;
        RaveAltsStockItem? item = SelectedRaveAltsStockItem;
        if (item == null)
            return;
        string accountType = item.Type;
        int qty = _raveAltsPurchaseQty;
        string credits = _raveAltsKeyInfo != null ? _raveAltsKeyInfo.FormattedCredits() : "---";
        var dialog = new ContentDialog
        {
            XamlRoot = RootLayout.XamlRoot,
            Title = "Confirm RaveAlts purchase",
            Content = $"Buy {qty} x {item.DisplayName} ({accountType})? Your balance is {credits} credits. When prechecking is enabled, invalid or banned accounts are auto-refunded.",
            PrimaryButtonText = "Confirm purchase",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await TryShowDialogAsync(dialog) != ContentDialogResult.Primary)
            return;
        await RunProviderOperationAsync(() => ExecuteRaveAltsPurchaseAsync(accountType, qty));
    }

    private async Task RefreshRaveAltsAllAsync()
    {
        if (_raveAltsLoading || _raveAltsPurchasing || !HasRaveAltsKey())
            return;
        _raveAltsLoading = true;
        _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Info, "ias.ravealts.loading");
        UpdateProviderUi();
        string key = _settings.RaveAltsApiKey;
        try
        {
            using var client = CreateRaveAltsClient(key);
            RaveAltsKeyInfo info = await client.GetKeyInfoAsync(_lifetime.Token);
            RaveAltsStock? stock = null;
            try
            {
                stock = await client.GetStockAsync(_lifetime.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log($"Unable to fetch RaveAlts stock: {TranslateStatus(ex).Describe()}");
            }
            List<RaveAltsHistoryEntry>? history = null;
            bool historyFailed = false;
            try
            {
                history = await client.GetHistoryAsync(RaveAltsClient.DefaultHistoryLimit, _lifetime.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                historyFailed = true;
                Log($"Unable to fetch RaveAlts history: {TranslateStatus(ex).Describe()}");
            }
            _raveAltsKeyInfo = info;
            if (stock != null)
            {
                _raveAltsStock = stock;
                _raveAltsStockItems.Clear();
                _raveAltsStockItems.AddRange(stock.Items);
                ClampRaveAltsStockSelection();
            }
            if (history != null)
            {
                _raveAltsHistory.Clear();
                _raveAltsHistory.AddRange(history);
                ClampRaveAltsHistorySelection();
                ReconcilePendingRaveAltsValidation(history);
            }
            int totalStock = _raveAltsStock != null ? _raveAltsStock.TotalCount() : 0;
            _raveAltsStatus = historyFailed
                ? ProviderStatus.Translatable(ProviderStatus.Tone.Info, "ias.ravealts.ready.noHistory",
                    totalStock, _raveAltsStockItems.Count)
                : ProviderStatus.Translatable(ProviderStatus.Tone.Success, "ias.ravealts.ready",
                    totalStock, _raveAltsStockItems.Count, _raveAltsHistory.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _raveAltsStatus = TranslateStatus(ex);
            Log($"Failed to refresh RaveAlts data: {_raveAltsStatus.Describe()}");
        }
        finally
        {
            _raveAltsLoading = false;
            UpdateProviderUi();
        }
    }

    private void ReconcilePendingRaveAltsValidation(List<RaveAltsHistoryEntry> entries)
    {
        if (!_raveAltsHasPendingValidation || string.IsNullOrWhiteSpace(_raveAltsPendingValidationOrderId))
            return;
        RaveAltsHistoryEntry? match = RaveAltsClient.FindOrder(entries, _raveAltsPendingValidationOrderId);
        if (match != null && !match.IsValidating)
        {
            _raveAltsHasPendingValidation = false;
            _raveAltsPendingValidationOrderId = null;
            StopRaveAltsPolling();
        }
    }

    private async Task FetchRaveAltsStockAndBalanceAsync(bool preserveStatus)
    {
        if (_raveAltsLoading || _raveAltsPurchasing)
            return;
        _raveAltsLoading = true;
        if (!preserveStatus)
            _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Info, "ias.ravealts.loadingStock");
        UpdateProviderUi();
        string key = _settings.RaveAltsApiKey;
        try
        {
            using var client = CreateRaveAltsClient(key);
            RaveAltsStock stock = await client.GetStockAsync(_lifetime.Token);
            RaveAltsKeyInfo? updatedInfo = null;
            if (!string.IsNullOrWhiteSpace(key))
            {
                try
                {
                    updatedInfo = await client.GetKeyInfoAsync(_lifetime.Token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Balance refresh is optional here.
                }
            }
            _raveAltsStock = stock;
            _raveAltsStockItems.Clear();
            _raveAltsStockItems.AddRange(stock.Items);
            if (updatedInfo != null)
                _raveAltsKeyInfo = updatedInfo;
            ClampRaveAltsStockSelection();
            if (!preserveStatus)
                _raveAltsStatus = ProviderStatus.Empty;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ProviderStatus status = TranslateStatus(ex);
            Log($"Failed to fetch RaveAlts stock: {status.Describe()}");
            if (!preserveStatus)
                _raveAltsStatus = status;
        }
        finally
        {
            _raveAltsLoading = false;
            UpdateProviderUi();
        }
    }

    private async Task FetchRaveAltsHistoryAsync(bool preserveStatus)
    {
        if (_raveAltsLoading || _raveAltsPurchasing || !HasRaveAltsKey())
            return;
        _raveAltsLoading = true;
        if (!preserveStatus)
            _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Info, "ias.ravealts.history.loading");
        UpdateProviderUi();
        string key = _settings.RaveAltsApiKey;
        try
        {
            using var client = CreateRaveAltsClient(key);
            List<RaveAltsHistoryEntry> entries = await client.GetHistoryAsync(RaveAltsClient.DefaultHistoryLimit, _lifetime.Token);
            _raveAltsHistory.Clear();
            _raveAltsHistory.AddRange(entries);
            ClampRaveAltsHistorySelection();
            ReconcilePendingRaveAltsValidation(entries);
            if (!preserveStatus)
            {
                _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Success,
                    "ias.ravealts.history.loaded", entries.Count);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _raveAltsStatus = TranslateStatus(ex);
            Log($"Failed to fetch RaveAlts history: {_raveAltsStatus.Describe()}");
        }
        finally
        {
            _raveAltsLoading = false;
            UpdateProviderUi();
        }
    }

    private async Task ExecuteRaveAltsPurchaseAsync(string accountType, int qty)
    {
        if (_raveAltsPurchasing || HasPendingRaveAltsValidation || string.IsNullOrWhiteSpace(accountType) || qty < 1)
            return;
        StopRaveAltsPolling();
        _raveAltsPurchasing = true;
        _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Info, "ias.ravealts.buy.purchasing");
        UpdateProviderUi();
        string key = _settings.RaveAltsApiKey;
        try
        {
            using var client = CreateRaveAltsClient(key);
            RaveAltsPurchaseResult result = await client.PurchaseAsync(accountType, qty, _lifetime.Token);
            RaveAltsKeyInfo? updatedInfo = null;
            try
            {
                updatedInfo = await client.GetKeyInfoAsync(_lifetime.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Keep delivered credentials even if balance refresh fails.
            }
            if (updatedInfo != null)
                _raveAltsKeyInfo = updatedInfo;
            _raveAltsLastPurchase = result;
            _raveAltsPurchasing = false;
            UpdateProviderUi();
            if (result.IsRefunded)
            {
                _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Warning,
                    "ias.ravealts.buy.refunded", RaveAltsClient.FormatCredits(result.Refunded));
                UpdateProviderUi();
                if (!_isShuttingDown && !_lifetime.IsCancellationRequested)
                    await FetchRaveAltsStockAndBalanceAsync(true);
                return;
            }
            if (result.IsValidating)
            {
                _raveAltsHasPendingValidation = true;
                _raveAltsPendingValidationOrderId = string.IsNullOrWhiteSpace(result.OrderId) ? null : result.OrderId;
                _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Warning,
                    "ias.ravealts.buy.validating",
                    string.IsNullOrEmpty(result.OrderId) ? "..." : result.OrderId);
                UpdateProviderUi();
                if (!string.IsNullOrWhiteSpace(_raveAltsPendingValidationOrderId))
                    StartRaveAltsPolling(_raveAltsPendingValidationOrderId);
                return;
            }
            await DeliverRaveAltsPurchaseResultAsync(result);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _raveAltsPurchasing = false;
            _raveAltsStatus = TranslateStatus(ex);
            Log($"RaveAlts purchase failed: {_raveAltsStatus.Describe()}");
            UpdateProviderUi();
            if (!_isShuttingDown && !_lifetime.IsCancellationRequested)
                await FetchRaveAltsStockAndBalanceAsync(true);
        }
        finally
        {
            _raveAltsPurchasing = false;
            UpdateProviderUi();
        }
    }

    private async Task DeliverRaveAltsPurchaseResultAsync(RaveAltsPurchaseResult result)
    {
        List<string> importable = result.ImportablePayloads();
        bool allImportable = importable.Count > 0 && importable.Count == result.Accounts.Count;
        if (allImportable && !result.HasPartialRefund)
        {
            foreach (string payload in importable)
            {
                if (!_raveAltsDeferredDeliveries.Contains(payload))
                    _raveAltsDeferredDeliveries.Add(payload);
            }
            _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Success,
                "ias.ravealts.buy.delivered", result.Accounts.Count);
            ShowProviderPanel(ProviderPanel.RaveAltsDelivery);
            UpdateProviderUi();
            ProviderImportOutcome? outcome = await OfferImportPayloadsAsync(importable, "RaveAlts");
            if (outcome != null)
            {
                RemoveDeferred(_raveAltsDeferredDeliveries, outcome.SucceededPayloads);
            }
            UpdateProviderUi();
            return;
        }
        if (result.Accounts.Count > 0)
        {
            foreach (string payload in importable)
            {
                if (!_raveAltsDeferredDeliveries.Contains(payload))
                    _raveAltsDeferredDeliveries.Add(payload);
            }
            _raveAltsStatus = result.HasPartialRefund
                ? ProviderStatus.Translatable(ProviderStatus.Tone.Warning, "ias.ravealts.buy.partialRefund",
                    result.Accounts.Count, RaveAltsClient.FormatCredits(result.Refunded))
                : ProviderStatus.Translatable(ProviderStatus.Tone.Success, "ias.ravealts.buy.delivered",
                    result.Accounts.Count);
            ShowProviderPanel(ProviderPanel.RaveAltsDelivery);
            UpdateProviderUi();
            return;
        }
        if (result.Refunded > 0.0)
        {
            _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Warning,
                "ias.ravealts.buy.refunded", RaveAltsClient.FormatCredits(result.Refunded));
            UpdateProviderUi();
            if (!_isShuttingDown && !_lifetime.IsCancellationRequested)
                await FetchRaveAltsStockAndBalanceAsync(true);
            return;
        }
        _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Warning, "ias.ravealts.buy.emptyDelivery");
        UpdateProviderUi();
        if (!_isShuttingDown && !_lifetime.IsCancellationRequested)
            await FetchRaveAltsStockAndBalanceAsync(true);
    }

    private void StartRaveAltsPolling(string orderId)
    {
        if (string.IsNullOrWhiteSpace(orderId))
            return;
        _raveAltsPollGeneration++;
        int gen = _raveAltsPollGeneration;
        var oldCts = _raveAltsPollCts;
        _raveAltsPollCts = null;
        try { oldCts?.Cancel(); } catch { }
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _raveAltsPollCts = cts;
        _raveAltsPollingValidation = true;
        CancellationToken token = cts.Token;
        string key = _settings.RaveAltsApiKey;
        _ = Task.Run(async () =>
        {
            try
            {
                for (int attempt = 1; attempt <= 10; attempt++)
                {
                    try
                    {
                        await Task.Delay(3000, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    if (token.IsCancellationRequested)
                        return;
                    try
                    {
                        using var client = CreateRaveAltsClient(key);
                        List<RaveAltsHistoryEntry> entries = await client.GetHistoryAsync(
                            RaveAltsClient.DefaultHistoryLimit, token).ConfigureAwait(false);
                        RaveAltsHistoryEntry? match = RaveAltsClient.FindOrder(entries, orderId);
                        if (match != null && !match.IsValidating)
                        {
                            RaveAltsKeyInfo? info = null;
                            try
                            {
                                info = await client.GetKeyInfoAsync(token).ConfigureAwait(false);
                            }
                            catch (Exception ex) when (ex is not OperationCanceledException)
                            {
                                // Optional balance refresh.
                            }
                            DispatcherQueue.TryEnqueue(() =>
                            {
                                if (token.IsCancellationRequested || gen != _raveAltsPollGeneration)
                                    return;
                                _ = HandleResolvedRaveAltsOrderAsync(entries, match, info, gen);
                            });
                            return;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        string safe = TranslateStatus(ex).Describe();
                        DispatcherQueue.TryEnqueue(() =>
                            Log($"RaveAlts validation poll attempt {attempt} failed: {safe}"));
                    }
                }
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (token.IsCancellationRequested || gen != _raveAltsPollGeneration)
                        return;
                    _raveAltsPollingValidation = false;
                    if (ReferenceEquals(_raveAltsPollCts, cts))
                        _raveAltsPollCts = null;
                    if (_providerPanel == ProviderPanel.RaveAltsBuy)
                    {
                        _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Warning,
                            "ias.ravealts.buy.validatingTimeout");
                    }
                    UpdateProviderUi();
                });
            }
            finally
            {
                cts.Dispose();
            }
        });
        UpdateProviderUi();
    }

    private async Task HandleResolvedRaveAltsOrderAsync(List<RaveAltsHistoryEntry> entries,
        RaveAltsHistoryEntry match, RaveAltsKeyInfo? info, int gen)
    {
        if (_isShuttingDown || gen != _raveAltsPollGeneration)
            return;
        _raveAltsPollGeneration++;
        _raveAltsPollingValidation = false;
        _raveAltsHasPendingValidation = false;
        _raveAltsPendingValidationOrderId = null;
        var cts = _raveAltsPollCts;
        _raveAltsPollCts = null;
        try { cts?.Cancel(); } catch { }
        if (info != null)
            _raveAltsKeyInfo = info;
        _raveAltsHistory.Clear();
        _raveAltsHistory.AddRange(entries);
        ClampRaveAltsHistorySelection();
        var asPurchase = new RaveAltsPurchaseResult(match.Status, match.OrderId, match.AccountType,
            match.Amount, match.CreditsRemoved, match.Refunded, match.Accounts);
        if (_providerOperationBusy || ViewModel.IsBusy)
        {
            _raveAltsLastPurchase = asPurchase;
            _raveAltsStatus = match.IsRefunded
                ? ProviderStatus.Translatable(ProviderStatus.Tone.Warning, "ias.ravealts.buy.refunded",
                    RaveAltsClient.FormatCredits(match.Refunded))
                : ProviderStatus.LiteralStatus(ProviderStatus.Tone.Success,
                    $"Order {match.OrderId} resolved. Open Purchase History to import the account(s).");
            UpdateProviderUi();
            return;
        }
        await RunProviderOperationAsync(async () =>
        {
            if (match.IsRefunded)
            {
                _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Warning,
                    "ias.ravealts.buy.refunded", RaveAltsClient.FormatCredits(match.Refunded));
                UpdateProviderUi();
                if (!_isShuttingDown && !_lifetime.IsCancellationRequested)
                    await FetchRaveAltsStockAndBalanceAsync(true);
                return;
            }
            _raveAltsLastPurchase = asPurchase;
            await DeliverRaveAltsPurchaseResultAsync(asPurchase);
        });
    }

    private void RaveAltsDismissValidation_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _raveAltsLoading || _raveAltsPurchasing)
            return;
        StopRaveAltsPolling();
        _raveAltsHasPendingValidation = false;
        _raveAltsPendingValidationOrderId = null;
        _raveAltsStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Info,
            "Cleared pending validation lock. Check Purchase History if the previous order completes later.");
        UpdateProviderUi();
    }

    private async void RaveAltsCheckStatus_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _raveAltsLoading || _raveAltsPurchasing
            || !HasRaveAltsKey() || !HasPendingRaveAltsValidation)
            return;
        await RunProviderOperationAsync(PollValidatingOrderOnceCoreAsync);
    }

    private async Task PollValidatingOrderOnceCoreAsync()
    {
        string? orderId = _raveAltsPendingValidationOrderId;
        // Stop background polling first so it cannot race and strand delivery resolution.
        StopRaveAltsPolling();
        int gen = _raveAltsPollGeneration;
        _raveAltsLoading = true;
        _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Info, "ias.ravealts.buy.checkingStatus");
        UpdateProviderUi();
        try
        {
            using var client = CreateRaveAltsClient(_settings.RaveAltsApiKey);
            List<RaveAltsHistoryEntry> entries = await client.GetHistoryAsync(
                RaveAltsClient.DefaultHistoryLimit, _lifetime.Token);
            RaveAltsHistoryEntry? match = string.IsNullOrWhiteSpace(orderId)
                ? null
                : RaveAltsClient.FindOrder(entries, orderId);
            RaveAltsKeyInfo? info = null;
            try
            {
                info = await client.GetKeyInfoAsync(_lifetime.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Optional balance refresh.
            }
            if (info != null)
                _raveAltsKeyInfo = info;
            _raveAltsHistory.Clear();
            _raveAltsHistory.AddRange(entries);
            ClampRaveAltsHistorySelection();
            bool stillExpected = _raveAltsPollGeneration == gen
                && _raveAltsHasPendingValidation
                && string.Equals(orderId ?? "", _raveAltsPendingValidationOrderId ?? "", StringComparison.Ordinal);
            if (!stillExpected)
            {
                UpdateProviderUi();
                return;
            }
            if (string.IsNullOrWhiteSpace(orderId))
            {
                _raveAltsStatus = ProviderStatus.LiteralStatus(ProviderStatus.Tone.Warning,
                    "Order ID was unavailable; check Purchase History or click Dismiss Pending when ready.");
                UpdateProviderUi();
                return;
            }
            if (match != null && !match.IsValidating)
            {
                _raveAltsPollGeneration++;
                _raveAltsPollingValidation = false;
                _raveAltsHasPendingValidation = false;
                _raveAltsPendingValidationOrderId = null;
                _raveAltsLoading = false;
                if (match.IsRefunded)
                {
                    _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Warning,
                        "ias.ravealts.buy.refunded", RaveAltsClient.FormatCredits(match.Refunded));
                    UpdateProviderUi();
                    if (!_isShuttingDown && !_lifetime.IsCancellationRequested)
                        await FetchRaveAltsStockAndBalanceAsync(true);
                    return;
                }
                var asPurchase = new RaveAltsPurchaseResult(match.Status, match.OrderId, match.AccountType,
                    match.Amount, match.CreditsRemoved, match.Refunded, match.Accounts);
                _raveAltsLastPurchase = asPurchase;
                await DeliverRaveAltsPurchaseResultAsync(asPurchase);
                return;
            }
            _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Warning,
                "ias.ravealts.buy.stillValidating");
            UpdateProviderUi();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _raveAltsStatus = TranslateStatus(ex);
            UpdateProviderUi();
        }
        finally
        {
            _raveAltsLoading = false;
            UpdateProviderUi();
        }
    }

    private void StopRaveAltsPolling()
    {
        _raveAltsPollGeneration++;
        var cts = _raveAltsPollCts;
        _raveAltsPollCts = null;
        try { cts?.Cancel(); } catch { }
        // Leaving the page stops background work, but the charge is still pending.
        _raveAltsPollingValidation = false;
        UpdateProviderUi();
    }

    private async void RaveAltsOpenHistory_Click(object sender, RoutedEventArgs e)
    {
        ShowProviderPanel(ProviderPanel.RaveAltsHistory);
        ClampRaveAltsHistorySelection();
        UpdateProviderUi();
        if (_raveAltsHistory.Count == 0 && !_raveAltsLoading && !_providerOperationBusy && !ViewModel.IsBusy)
        {
            if (HasRaveAltsKey())
                await RunProviderOperationAsync(() => FetchRaveAltsHistoryAsync(false));
            else
            {
                _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Error, "ias.error.ravealts.missingKey");
                UpdateProviderUi();
            }
        }
    }

    private async void RaveAltsRefreshHistory_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _raveAltsLoading || _raveAltsPurchasing)
            return;
        if (!HasRaveAltsKey())
        {
            _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Error, "ias.error.ravealts.missingKey");
            UpdateProviderUi();
            return;
        }
        await RunProviderOperationAsync(() => FetchRaveAltsHistoryAsync(false));
    }

    private void RaveAltsPrevHistory_Click(object sender, RoutedEventArgs e)
    {
        if (_raveAltsHistory.Count == 0)
            return;
        _raveAltsSelectedHistoryIndex = (_raveAltsSelectedHistoryIndex - 1 + _raveAltsHistory.Count) % _raveAltsHistory.Count;
        UpdateProviderUi();
    }

    private void RaveAltsNextHistory_Click(object sender, RoutedEventArgs e)
    {
        if (_raveAltsHistory.Count == 0)
            return;
        _raveAltsSelectedHistoryIndex = (_raveAltsSelectedHistoryIndex + 1) % _raveAltsHistory.Count;
        UpdateProviderUi();
    }

    private void RaveAltsBackToOverview_Click(object sender, RoutedEventArgs e)
    {
        ShowProviderPanel(ProviderPanel.RaveAltsOverview);
        UpdateProviderUi();
    }

    private async void RaveAltsImportAll_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _raveAltsLoading || _raveAltsPurchasing)
            return;
        List<string> payloads = CollectRaveAltsImportablePayloads();
        if (payloads.Count == 0)
            return;
        await RunProviderOperationAsync(async () =>
        {
            ProviderImportOutcome outcome = await ImportProviderPayloadsCoreAsync(payloads, "RaveAlts");
            RemoveDeferred(_raveAltsDeferredDeliveries, outcome.SucceededPayloads);
            UpdateProviderUi();
        });
    }

    private async void RaveAltsImportDelivery_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _raveAltsLoading || _raveAltsPurchasing)
            return;
        RaveAltsPurchaseResult? last = _raveAltsLastPurchase;
        if (last == null || last.IsRefunded)
            return;
        List<string> payloads = last.ImportablePayloads();
        if (payloads.Count == 0)
            return;
        await RunProviderOperationAsync(async () =>
        {
            ProviderImportOutcome outcome = await ImportProviderPayloadsCoreAsync(payloads, "RaveAlts");
            RemoveDeferred(_raveAltsDeferredDeliveries, outcome.SucceededPayloads);
            UpdateProviderUi();
        });
    }

    private async void RaveAltsImportSelectedHistory_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _raveAltsLoading || _raveAltsPurchasing)
            return;
        RaveAltsHistoryEntry? entry = CurrentRaveAltsHistoryEntry;
        if (entry == null)
            return;
        List<string> payloads = entry.ImportablePayloads();
        if (payloads.Count == 0)
            return;
        await RunProviderOperationAsync(async () =>
        {
            ProviderImportOutcome outcome = await ImportProviderPayloadsCoreAsync(payloads,
                $"RaveAlts order {(string.IsNullOrEmpty(entry.OrderId) ? "-" : entry.OrderId)}");
            RemoveDeferred(_raveAltsDeferredDeliveries, outcome.SucceededPayloads);
            UpdateProviderUi();
        });
    }

    private void RaveAltsCopyDelivery_Click(object sender, RoutedEventArgs e)
    {
        RaveAltsPurchaseResult? last = _raveAltsLastPurchase;
        if (last == null)
            return;
        List<string> lines = RaveAltsClient.ExtractCredentialLines(last.Accounts);
        if (lines.Count == 0)
            return;
        if (CopyTextToClipboard(ProviderHttp.JoinLines(lines), sensitive: true))
            _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Success, "ias.ravealts.copied", lines.Count);
        UpdateProviderUi();
    }

    private void RaveAltsCopySelectedHistory_Click(object sender, RoutedEventArgs e)
    {
        RaveAltsHistoryEntry? entry = CurrentRaveAltsHistoryEntry;
        if (entry == null)
            return;
        List<string> lines = entry.CredentialLines();
        if (lines.Count == 0)
            return;
        if (CopyTextToClipboard(ProviderHttp.JoinLines(lines), sensitive: true))
            _raveAltsStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Success, "ias.ravealts.copied", lines.Count);
        UpdateProviderUi();
    }

    private async void RaveAltsAccountDataFromOverview_Click(object sender, RoutedEventArgs e) =>
        await OpenRaveAltsAccountDataAsync(ProviderPanel.RaveAltsOverview, CollectRaveAltsEmails());

    private async void RaveAltsAccountDataFromDelivery_Click(object sender, RoutedEventArgs e) =>
        await OpenRaveAltsAccountDataAsync(ProviderPanel.RaveAltsDelivery,
            _raveAltsLastPurchase?.Emails() ?? new List<string>());

    private async void RaveAltsAccountDataFromHistory_Click(object sender, RoutedEventArgs e) =>
        await OpenRaveAltsAccountDataAsync(ProviderPanel.RaveAltsHistory,
            CurrentRaveAltsHistoryEntry?.Emails() ?? new List<string>());

    private async Task OpenRaveAltsAccountDataAsync(ProviderPanel returnPanel, IEnumerable<string> emails)
    {
        if (_providerOperationBusy || ViewModel.IsBusy)
            return;
        _raveAltsDataReturnPanel = returnPanel;
        PrepareRaveAltsAccountData(emails);
        RaveAltsEmailBox.Text = _raveAltsSavedEmailInput;
        ShowProviderPanel(ProviderPanel.RaveAltsAccountData);
        if (!string.IsNullOrWhiteSpace(_raveAltsSavedEmailInput)
            && !_providerOperationBusy && !ViewModel.IsBusy)
        {
            await RunProviderOperationAsync(() => LookupRaveAltsAccountDataCoreAsync(_raveAltsSavedEmailInput));
        }
    }

    private void PrepareRaveAltsAccountData(IEnumerable<string>? emails)
    {
        _raveAltsContextEmails.Clear();
        if (emails != null)
            _raveAltsContextEmails.AddRange(emails);
        _raveAltsSelectedEmailIndex = 0;
        _raveAltsSavedEmailInput = _raveAltsContextEmails.Count > 0
            ? _raveAltsContextEmails[0]
            : "";
        ClearRaveAltsAccountData();
    }

    private void ClearRaveAltsAccountData()
    {
        _raveAltsDataVersion++;
        _raveAltsAccountData = null;
        _raveAltsAccountDataLines.Clear();
        _raveAltsDataPage = 0;
        _raveAltsDataStatus = ProviderStatus.Empty;
    }

    private void RaveAltsPrevEmail_Click(object sender, RoutedEventArgs e)
    {
        if (_raveAltsContextEmails.Count == 0)
            return;
        _raveAltsSelectedEmailIndex = (_raveAltsSelectedEmailIndex - 1 + _raveAltsContextEmails.Count) % _raveAltsContextEmails.Count;
        _raveAltsSavedEmailInput = _raveAltsContextEmails[_raveAltsSelectedEmailIndex];
        RaveAltsEmailBox.Text = _raveAltsSavedEmailInput;
        UpdateProviderUi();
    }

    private void RaveAltsNextEmail_Click(object sender, RoutedEventArgs e)
    {
        if (_raveAltsContextEmails.Count == 0)
            return;
        _raveAltsSelectedEmailIndex = (_raveAltsSelectedEmailIndex + 1) % _raveAltsContextEmails.Count;
        _raveAltsSavedEmailInput = _raveAltsContextEmails[_raveAltsSelectedEmailIndex];
        RaveAltsEmailBox.Text = _raveAltsSavedEmailInput;
        UpdateProviderUi();
    }

    private async void RaveAltsLookupAccountData_Click(object sender, RoutedEventArgs e)
    {
        if (_providerOperationBusy || ViewModel.IsBusy || _raveAltsLoading || _raveAltsPurchasing || !HasRaveAltsKey())
            return;
        string email = (RaveAltsEmailBox.Text ?? "").Trim();
        _raveAltsSavedEmailInput = email;
        await RunProviderOperationAsync(() => LookupRaveAltsAccountDataCoreAsync(email));
    }

    private async Task LookupRaveAltsAccountDataCoreAsync(string rawEmail)
    {
        string email = (rawEmail ?? "").Trim();
        _raveAltsSavedEmailInput = email;
        if (email.Length == 0)
        {
            _raveAltsDataStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Error, "ias.ravealts.data.enterEmail");
            UpdateProviderUi();
            return;
        }
        if (_raveAltsLoading || !HasRaveAltsKey())
            return;
        _raveAltsLoading = true;
        ClearRaveAltsAccountData();
        int version = _raveAltsDataVersion;
        _raveAltsDataStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Info, "ias.ravealts.data.loading");
        UpdateProviderUi();
        try
        {
            using var client = CreateRaveAltsClient(_settings.RaveAltsApiKey);
            RaveAltsAccountData data = await client.GetAccountDataAsync(email, _lifetime.Token);
            if (version != _raveAltsDataVersion)
                return;
            var lines = data.Fields.Select(entry => $"{entry.Key}: {entry.Value}").ToList();
            _raveAltsAccountData = data;
            _raveAltsAccountDataLines.Clear();
            _raveAltsAccountDataLines.AddRange(lines);
            _raveAltsDataPage = 0;
            _raveAltsDataStatus = lines.Count == 0
                ? ProviderStatus.Translatable(ProviderStatus.Tone.Info, "ias.ravealts.data.empty")
                : ProviderStatus.Translatable(ProviderStatus.Tone.Success, "ias.ravealts.data.loaded", lines.Count);
        }
        catch (RaveAltsException ex) when (string.Equals(ex.ErrorType, "not_found", StringComparison.OrdinalIgnoreCase))
        {
            if (version == _raveAltsDataVersion)
                _raveAltsDataStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Warning, "ias.ravealts.data.notFound");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (version == _raveAltsDataVersion)
                _raveAltsDataStatus = TranslateStatus(ex);
            Log($"Failed to query RaveAlts account data ({ex.GetType().Name}).");
        }
        finally
        {
            _raveAltsLoading = false;
            UpdateProviderUi();
        }
    }

    private void RaveAltsPrevDataPage_Click(object sender, RoutedEventArgs e)
    {
        if (_raveAltsDataPage > 0)
        {
            _raveAltsDataPage--;
            UpdateProviderUi();
        }
    }

    private void RaveAltsNextDataPage_Click(object sender, RoutedEventArgs e)
    {
        if (_raveAltsDataPage + 1 < TotalRaveAltsDataPages())
        {
            _raveAltsDataPage++;
            UpdateProviderUi();
        }
    }

    private void RaveAltsCopyAccountDataJson_Click(object sender, RoutedEventArgs e)
    {
        if (_raveAltsAccountData == null)
            return;
        if (CopyTextToClipboard(_raveAltsAccountData.RawJson, sensitive: true))
            _raveAltsDataStatus = ProviderStatus.Translatable(ProviderStatus.Tone.Success, "ias.ravealts.data.copied");
        UpdateProviderUi();
    }

    private void RaveAltsDataBack_Click(object sender, RoutedEventArgs e)
    {
        ShowProviderPanel(_raveAltsDataReturnPanel);
        UpdateProviderUi();
    }

    // ---------------------------------------------------------------------
    // Shared provider delivery import
    // ---------------------------------------------------------------------

    private async Task<ProviderImportOutcome?> OfferImportPayloadsAsync(IReadOnlyList<string> payloads, string origin)
    {
        if (payloads.Count == 0)
            return null;
        var dialog = new ContentDialog
        {
            XamlRoot = RootLayout.XamlRoot,
            Title = $"Import {payloads.Count} delivered account(s)?",
            Content = $"{origin} delivered {payloads.Count} importable account(s). Import them now? Authentication can take a few seconds per account.",
            PrimaryButtonText = "Import",
            CloseButtonText = "Later",
            DefaultButton = ContentDialogButton.Primary
        };
        if (await TryShowDialogAsync(dialog) != ContentDialogResult.Primary)
            return null;
        return await ImportProviderPayloadsCoreAsync(payloads, origin);
    }

    private async Task<ProviderImportOutcome> ImportProviderPayloadsCoreAsync(
        IReadOnlyList<string> payloads, string origin)
    {
        var results = new List<(string Label, ImportResult Result, string Payload)>();
        for (int index = 0; index < payloads.Count; index++)
        {
            _lifetime.Token.ThrowIfCancellationRequested();
            string label = $"{origin} delivery {index + 1}/{payloads.Count}";
            string payload = payloads[index];
            try
            {
                ImportResult result = await ImportAccountTextCoreAsync(payload, label);
                results.Add((label, result, payload));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log($"{label}: unexpected import error ({ex.GetType().Name}).");
                results.Add((label, new ImportResult(false, "Unexpected import error."), payload));
            }
            if (index < payloads.Count - 1)
                await Task.Delay(TimeSpan.FromSeconds(2), _lifetime.Token);
        }
        int imported = results.Count(r => r.Result.Success);
        var failures = results.Where(r => !r.Result.Success).ToList();
        var succeeded = results.Where(r => r.Result.Success).Select(r => r.Payload)
            .ToHashSet(StringComparer.Ordinal);
        string message = $"Imported {imported} of {results.Count} {origin} account(s).";
        if (failures.Count > 0)
        {
            message += Environment.NewLine + string.Join(Environment.NewLine,
                failures.Select(f => $"{f.Label}: {f.Result.Detail}"));
        }
        InfoBarSeverity severity = imported == results.Count
            ? InfoBarSeverity.Success
            : imported > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Error;
        ShowNotice("Provider import complete", message, severity);
        return new ProviderImportOutcome(imported, results.Count,
            failures.Select(f => f.Label).ToList(), succeeded);
    }
}
