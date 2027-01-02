using System.Net;
using System.Text;
using System.Text.Json;
using LunarCookies.Core;

internal static class ProviderClientTests
{
    public static IEnumerable<(string Name, Action Run)> GetTests()
    {
        yield return ("Localts errors omit sensitive response and transport details", TestLocaltsErrorPrivacy);
        yield return ("Localts parse profile, products and purchase", TestLocaltsBasicParsing);
        yield return ("Localts parse orders, packaged, pending and refunded orders", TestLocaltsOrders);
        yield return ("Localts parse replacement result and extract order accounts", TestLocaltsReplacementAndExtraction);
        yield return ("Localts client sends key, purchase query and multipart replacement", TestLocaltsHttpCompatibility);
        yield return ("RaveAlts parse stock and key info with redaction", TestRaveAltsStockAndKeyInfo);
        yield return ("RaveAlts parse purchase account formats and refunds", TestRaveAltsPurchaseFormats);
        yield return ("RaveAlts parse validating and refunded purchases", TestRaveAltsPurchaseStates);
        yield return ("RaveAlts parse account data with redaction and truncation", TestRaveAltsAccountData);
        yield return ("RaveAlts parse history variants and find order", TestRaveAltsHistory);
        yield return ("RaveAlts error mapping and HTTP 200 body errors", TestRaveAltsErrors);
        yield return ("RaveAlts payload extraction and raw normalization", TestRaveAltsPayloads);
        yield return ("RaveAlts formatting and amount validation", TestRaveAltsFormatting);
        yield return ("RaveAlts client sends bearer header, purchase body and scrubs keys", TestRaveAltsHttpCompatibility);
        yield return ("RaveAlts cancellation propagation and error scrubbing", TestRaveAltsCancellationAndScrubbing);
        yield return ("Localts missing proof file, pagination and HTTP error mapping", TestLocaltsErrorsAndPagination);
        yield return ("AppSettingsStore atomic save and secret round-trip", TestAppSettingsStore);
        yield return ("Provider delivered payloads parse as cookie/token accounts", TestProviderPayloadParsing);
    }

    private static void TestLocaltsErrorPrivacy()
    {
        const string marker = "private-test-value";
        void Check(Func<HttpRequestMessage, Task<HttpResponseMessage>> send, string expectedKey)
        {
            using var handler = new RecordingHandler(send);
            using var client = new LocaltsClient(marker, "https://example.invalid", handler);
            try
            {
                client.GetMeAsync().GetAwaiter().GetResult();
                throw new InvalidOperationException("Expected a Localts error.");
            }
            catch (LocaltsException error)
            {
                Assert(error.TranslationKey == expectedKey);
                Assert(!error.ToString().Contains(marker));
                Assert(!string.Join(" ", error.Args).Contains(marker));
                Assert(!ProviderStatus.FromThrowable(error, error.TranslationKey, error.Args).Describe().Contains(marker));
            }
        }

        Check(_ => Task.FromResult(Json("""["private-test-value"]""")), "ias.error.localts.failed");
        Check(_ => Task.FromResult(Json("""{"private-test-value":""")), "ias.error.localts.failed");
        Check(_ => Task.FromResult(Json("""{"success":false,"error":"private-test-value"}""")), "ias.error.localts.failed");
        Check(_ => Task.FromResult(Json("""{"success":false,"error":"out of stock private-test-value"}""")), "ias.localts.buy.outOfStock");
        Check(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"message":"private-test-value"}""")
        }), "ias.error.localts.http");
        Check(_ => throw new HttpRequestException(marker), "ias.error.localts.network");
    }

    private static void TestLocaltsBasicParsing()
    {
        JsonElement meJson = Parse("""
            {"success":true,"username":"exampleuser","balance":1250}
            """);
        LocaltsMe me = LocaltsClient.ParseMe(meJson);
        Assert(me.Success && me.Username == "exampleuser" && me.Balance == 1250);

        JsonElement productsJson = Parse("""
            {"success":true,"products":[{"id":"prod_1","name":"Minecraft Refresh Alt",
            "description":"Full access refresh token","category":"Minecraft","priceInCredits":150,
            "stock":42,"type":"text","logoUrl":"/api/product/prod_1/gallery/logo",
            "tags":["new","popular"],"quantityDiscounts":{"5":10,"10":20}}]}
            """);
        List<LocaltsProduct> products = LocaltsClient.ParseProducts(productsJson);
        Assert(products.Count == 1);
        LocaltsProduct p = products[0];
        Assert(p.Id == "prod_1" && p.Name == "Minecraft Refresh Alt" && p.PriceInCredits == 150 && p.Stock == 42);
        Assert(p.Description == "Full access refresh token" && p.Category == "Minecraft" && p.Type == "text");
        Assert(p.LogoUrl == "/api/product/prod_1/gallery/logo" && p.Tags.Count == 2);
        Assert(p.QuantityDiscounts["5"] == 10 && p.QuantityDiscounts["10"] == 20);

        JsonElement purchaseJson = Parse("""{"success":true,"orderId":"ord_999"}""");
        Assert(LocaltsClient.ParsePurchaseResult(purchaseJson).OrderId == "ord_999");
        JsonElement kebabPurchase = Parse("""{"success":true,"order-id":"ord_kebab_123"}""");
        Assert(LocaltsClient.ParsePurchaseResult(kebabPurchase).OrderId == "ord_kebab_123");

        JsonElement empty = Parse("{}");
        LocaltsMe emptyMe = LocaltsClient.ParseMe(empty);
        Assert(emptyMe.Success && emptyMe.Username == "" && emptyMe.Balance == 0);
        Assert(LocaltsClient.ParseProducts(empty).Count == 0);
        Assert(LocaltsClient.ParseOrdersPage(empty).Orders.Count == 0);
        Assert(!LocaltsClient.ParseOrder(empty).HasPackagedItems);
        Assert(LocaltsClient.ParseReplacementResult(empty).Success);
    }

    private static void TestLocaltsOrders()
    {
        JsonElement pageJson = Parse("""
            {"success":true,"orders":[{"id":"ord_1","productId":"prod_1","productType":"Text","timestamp":1711720800000}],
            "page":0,"size":25,"totalPages":2,"totalElements":35}
            """);
        LocaltsOrdersPage page = LocaltsClient.ParseOrdersPage(pageJson);
        Assert(page.Success && page.Orders.Count == 1 && page.Orders[0].Id == "ord_1");
        Assert(page.Page == 0 && page.Size == 25 && page.TotalPages == 2 && page.TotalElements == 35);

        JsonElement packagedJson = Parse("""
            {"success":true,"order-id":"ord_123","status":"PACKAGED","order-status":"COMPLETE",
            "product-name":"Minecraft Refresh Alt","items":[
            {"id":"item_1","content":"PlayerOne:M.C512_BAY.0.U.MsaArtifacts.TEST-FAKE-TOKEN-1234567890123456789012345678901234567890"},
            {"id":"item_2","content":"PlayerTwo:M.C512_BAY.0.U.MsaArtifacts.TEST-FAKE-TOKEN-0987654321098765432109876543210987654321"}]}
            """);
        LocaltsOrder packaged = LocaltsClient.ParseOrder(packagedJson);
        Assert(packaged.Success && packaged.OrderId == "ord_123" && packaged.Status == "PACKAGED");
        Assert(packaged.OrderStatus == "COMPLETE" && packaged.ProductName == "Minecraft Refresh Alt");
        Assert(packaged.HasPackagedItems && packaged.Items.Count == 2);

        JsonElement pendingJson = Parse("""
            {"success":true,"order-id":"ord_pending","status":"PENDING","order-status":"PENDING","items":[]}
            """);
        LocaltsOrder pending = LocaltsClient.ParseOrder(pendingJson);
        Assert(pending.Status == "PENDING" && !pending.HasPackagedItems && pending.Items.Count == 0);

        JsonElement refundedJson = Parse("""
            {"success":true,"order-id":"ord_ref","status":"PACKAGED","order-status":"PARTIALLY_REFUNDED",
            "refunded-credits":150,"refunded-items":1,
            "replacement":{"id":"rep_1","status":"ACCEPTED","items":1},
            "product-name":"Minecraft Refresh Alt",
            "items":[{"id":"item_ok","content":"PlayerGood:M.C512_BAY.0.U.MsaArtifacts.TEST-FAKE"}]}
            """);
        LocaltsOrder partiallyRefunded = LocaltsClient.ParseOrder(refundedJson);
        Assert(partiallyRefunded.RefundedCredits == 150 && partiallyRefunded.RefundedItems == 1);
        Assert(partiallyRefunded.Replacement is { Id: "rep_1", Status: "ACCEPTED", Items: 1 });
        Assert(partiallyRefunded.Items.Count == 1 && partiallyRefunded.HasPackagedItems);

        JsonElement fullyRefundedJson = Parse("""
            {"success":true,"order-id":"ord_fully_refunded","status":"PACKAGED","order-status":"REFUNDED",
            "items":[{"id":"item_dead","content":"PlayerDead:M.C512_BAY.0.U.MsaArtifacts.FAKE-TOKEN"}]}
            """);
        LocaltsOrder fullyRefunded = LocaltsClient.ParseOrder(fullyRefundedJson);
        Assert(!fullyRefunded.HasPackagedItems);
    }

    private static void TestLocaltsReplacementAndExtraction()
    {
        JsonElement replacementJson = Parse("""
            {"success":true,"replacementId":"rep_999","redirect":"/user/replacements/rep_999"}
            """);
        LocaltsReplacementResult res = LocaltsClient.ParseReplacementResult(replacementJson);
        Assert(res.Success && res.ReplacementId == "rep_999" && res.Redirect == "/user/replacements/rep_999");

        JsonElement orderJson = Parse("""
            {"success":true,"order-id":"ord_extract","status":"PACKAGED","order-status":"COMPLETE",
            "items":[
            {"id":"item_1","content":"Thanks for choosing Localts!\nPlayerOne:M.C512_BAY.0.U.MsaArtifacts.TOKEN1_1234567890123456789012345678901234567890"},
            {"id":"item_2","content":"PlayerTwo:M.C512_BAY.0.U.MsaArtifacts.TOKEN2_1234567890123456789012345678901234567890"}]}
            """);
        LocaltsOrder order = LocaltsClient.ParseOrder(orderJson);
        List<string> contents = LocaltsClient.ExtractOrderAccountContents(order);
        Assert(contents.Count == 2);
        Assert(contents[0].Contains("M.C512_BAY.0.U.MsaArtifacts.TOKEN1"));
        Assert(contents[1].Contains("M.C512_BAY.0.U.MsaArtifacts.TOKEN2"));
    }

    private static void TestLocaltsHttpCompatibility()
    {
        string? seenHeader = null;
        bool? sawNoKeyProducts = null;
        string? replaceBody = null;
        string? replaceContentType = null;
        string? purchasePath = null;
        var handler = new RecordingHandler(async request =>
        {
            string path = request.RequestUri!.PathAndQuery;
            if (request.Method == HttpMethod.Get && path == "/v1/me")
            {
                seenHeader = request.Headers.TryGetValues("X-API-Key", out var keys) ? keys.Single() : null;
                return Json("""{"success":true,"username":"keyuser","balance":42}""");
            }
            if (request.Method == HttpMethod.Get && path == "/v1/products")
            {
                sawNoKeyProducts = request.Headers.TryGetValues("X-API-Key", out _);
                return Json("""{"success":true,"products":[]}""");
            }
            if (request.Method == HttpMethod.Post && path.StartsWith("/v1/products/prod_1/purchase?amount=2", StringComparison.Ordinal))
            {
                purchasePath = path;
                return Json("""{"success":true,"orderId":"ord_1"}""");
            }
            if (request.Method == HttpMethod.Post && path == "/v1/orders/ord_1/replace")
            {
                replaceContentType = request.Content?.Headers.ContentType?.MediaType;
                replaceBody = await request.Content!.ReadAsStringAsync();
                return Json("""{"success":true,"replacementId":"rep_1","redirect":"/user/replacements/rep_1"}""");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var client = new LocaltsClient("localts-key", "https://localts.store/v1", handler);
        LocaltsMe me = client.GetMeAsync().GetAwaiter().GetResult();
        Assert(me.Username == "keyuser" && me.Balance == 42);
        Assert(seenHeader == "localts-key");

        using var noKeyClient = new LocaltsClient("", "https://localts.store/v1", handler);
        _ = noKeyClient.GetProductsAsync().GetAwaiter().GetResult();
        Assert(sawNoKeyProducts == false);

        LocaltsPurchaseResult purchase = client.PurchaseAsync("prod_1", 2).GetAwaiter().GetResult();
        Assert(purchase.OrderId == "ord_1" && purchasePath == "/v1/products/prod_1/purchase?amount=2");
        string tempFile = Path.Combine(Path.GetTempPath(), "lunar-provider-test-" + Guid.NewGuid().ToString("N") + ".png");
        byte[] proof = Encoding.UTF8.GetBytes("proof-bytes");
        File.WriteAllBytes(tempFile, proof);
        try
        {
            LocaltsReplacementResult replacement = client.RequestReplacementAsync(
                "ord_1", "Missing password", 1, "invalid", new[] { tempFile }).GetAwaiter().GetResult();
            Assert(replacement.ReplacementId == "rep_1" && replacement.Redirect == "/user/replacements/rep_1");
            Assert(replaceContentType == "multipart/form-data");
            string text = replaceBody ?? "";
            Assert(text.Contains("name=\"details\"") && text.Contains("Missing password"));
            Assert(text.Contains("name=\"amount\"") && text.Contains("\r\n\r\n1\r\n"));
            Assert(text.Contains("name=\"issue\"") && text.Contains("invalid"));
            Assert(text.Contains("name=\"files\"; filename=\"lunar-provider-test-") && text.Contains("proof-bytes"));
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    private static void TestRaveAltsStockAndKeyInfo()
    {
        JsonElement stockJson = Parse("""
            {"status":"success","stock":{"donutsmp_1m":4,"unban_cookies":15,"hypixel_banned":0}}
            """);
        RaveAltsStock stock = RaveAltsClient.ParseStock(stockJson);
        Assert(stock.Items.Count == 3 && stock.TotalCount() == 19 && stock.InStockTypeCount() == 2);
        Assert(stock.CountFor("unban_cookies") == 15);
        Assert(stock.Items[0].DisplayName == "DonutSMP 1M");
        Assert(stock.Items[1].DisplayName == "Unban Cookies");

        JsonElement keyJson = Parse("""
            {"status":"success","available_credits":500,"required_credits":0,
            "request_summary":{"key_checked":"rave_secret_api_key_987654","timestamp":1700000000},
            "accounts":[]}
            """);
        RaveAltsKeyInfo info = RaveAltsClient.ParseKeyInfo(keyJson);
        Assert(info.FormattedCredits() == "500" && info.Timestamp == 1700000000L);
        Assert(!info.KeyMasked.Contains("secret_api_key") && !info.ToString()!.Contains("secret_api_key"));
        Assert(RaveAltsClient.ParseStock(Parse("{}")).Items.Count == 0);
        Assert(RaveAltsClient.ParseKeyInfo(Parse("{}")).AvailableCredits == 0.0);
    }

    private static void TestRaveAltsPurchaseFormats()
    {
        JsonElement json = Parse("""
            {"status":"success",
            "request_summary":{"order_id":"abc-123-def","account_type":"mixed_test","amount":4,"credits_removed":200,"refunded":0},
            "accounts":[
            {"email":"user1@example.com","password":"secretPassword1"},
            {"email":"user2@example.com","password":"secretPassword2","auth_token":"eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiIxMjMifQ.fakesig"},
            {"cookie":"login.live.com\tFALSE\t/\tTRUE\t3784011825\t__Host-MSAAUTHP\t11-M.C000_EXAMPLE.FAKE","filename":"acc.txt"},
            {"raw":"M.C512_BAY.0.U.MsaArtifacts.FAKE-TEST-REFRESH-TOKEN-12345678901234567890"}]}
            """);
        RaveAltsPurchaseResult res = RaveAltsClient.ParsePurchaseResult(json);
        Assert(res.IsSuccess && res.OrderId == "abc-123-def" && res.Accounts.Count == 4);
        Assert(res.Accounts[0].FormatKind == RaveAltsAccount.Format.EmailPass);
        Assert(res.Accounts[1].FormatKind == RaveAltsAccount.Format.EmailPassToken);
        Assert(res.Accounts[2].FormatKind == RaveAltsAccount.Format.Cookie);
        Assert(res.Accounts[3].FormatKind == RaveAltsAccount.Format.Raw);
        Assert(!res.Accounts[0].IsImportable && res.Accounts[1].IsImportable
            && res.Accounts[2].IsImportable && res.Accounts[3].IsImportable);
        Assert(res.ImportablePayloads().Count == 3 && res.Emails().Count == 2);
        Assert(!res.Accounts[0].SafeLabel().Contains("secretPassword1"));
        Assert(!res.Accounts[0].ToString().Contains("secretPassword1"));

        JsonElement partialJson = Parse("""
            {"status":"success","request_summary":{"order_id":"ord-partial","account_type":"email_pass",
            "amount":2,"credits_removed":150,"refunded":50},
            "accounts":[{"email":"a@example.com","password":"p1"},{"email":"b@example.com","password":"p2"}]}
            """);
        RaveAltsPurchaseResult partial = RaveAltsClient.ParsePurchaseResult(partialJson);
        Assert(partial.IsSuccess && partial.HasPartialRefund && !partial.IsRefunded);
        Assert(RaveAltsClient.FormatCredits(partial.Refunded) == "50");
    }

    private static void TestRaveAltsPurchaseStates()
    {
        JsonElement validatingJson = Parse("""
            {"status":"validating","request_summary":{"order_id":"ord-val-1","account_type":"hypixel_unban",
            "amount":1,"credits_removed":50,"refunded":0},"accounts":[]}
            """);
        RaveAltsPurchaseResult validating = RaveAltsClient.ParsePurchaseResult(validatingJson);
        Assert(validating.IsValidating && validating.OrderId == "ord-val-1");

        JsonElement refundedJson = Parse("""
            {"status":"refunded","request_summary":{"order_id":"ord-ref-1","account_type":"hypixel_unban",
            "amount":0,"credits_removed":50,"refunded":50},"accounts":[]}
            """);
        RaveAltsPurchaseResult refunded = RaveAltsClient.ParsePurchaseResult(refundedJson);
        Assert(refunded.IsRefunded && !refunded.HasPartialRefund);
    }

    private static void TestRaveAltsAccountData()
    {
        JsonElement json = Parse("""
            {"status":"success","data":{"username":"SamplePlayer","hypixel":{"rank":"VIP+","banned":false},
            "password":"should-never-display","pwd":"also-secret-pwd","api_key":"secret-api-key-val",
            "api-key":"secret-hyphen-key","xsts":"secret-xsts-val","auth_token":"should-never-display-token",
            "blob":"eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiIxMjMifQ.fakesig",
            "header":"Bearer eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiI0NTYifQ.bearersig",
            "deep":{"a":{"b":{"c":{"d":{"e":{"f":{"g":{"h":{"i":"deep-secret"}}}}}}}}}}}
            """);
        RaveAltsAccountData data = RaveAltsClient.ParseAccountData("user@example.com", json);
        Assert(data.Fields["username"] == "SamplePlayer");
        Assert(data.Fields["hypixel.rank"] == "VIP+");
        Assert(data.Fields["hypixel.banned"] == "false");
        foreach (string key in new[] { "password", "pwd", "api_key", "api-key", "xsts", "auth_token", "blob", "header" })
            Assert(data.Fields[key] == "[redacted]");
        foreach (string secret in new[] { "should-never-display", "also-secret-pwd", "secret-api-key-val",
                     "secret-hyphen-key", "secret-xsts-val", "fakesig", "bearersig", "deep-secret" })
            Assert(!data.RawJson.Contains(secret));
        Assert(data.RawJson.Contains("[truncated]"));
    }

    private static void TestRaveAltsHistory()
    {
        JsonElement objJson = Parse("""
            {"status":"success","history":[
            {"order_id":"h-1","account_type":"unban_cookies","status":"success","amount":1,"credits_removed":25,"refunded":0,
            "accounts":[{"cookie":"login.live.com\tFALSE\t/\tTRUE\t3784011825\t__Host-MSAAUTHP\t11-M.C000_FAKE","filename":"c.txt"}]},
            {"order_id":"h-2","account_type":"hypixel_unban","status":"refunded","credits_removed":25,"refunded":25,
            "accounts":[{"cookie":"login.live.com\tFALSE\t/\tTRUE\t3784011825\t__Host-MSAAUTHP\t11-M.C000_DEAD","filename":"dead.txt"}]}]}
            """);
        List<RaveAltsHistoryEntry> entries = RaveAltsClient.ParseHistory(objJson);
        Assert(entries.Count == 2);
        Assert(entries[0].ImportablePayloads().Count == 1);
        Assert(entries[1].ImportablePayloads().Count == 0);

        JsonElement arrJson = Parse("""
            [{"id":"arr-1","product":"donutsmp_1m","status":"validating","cost":12.5}]
            """);
        List<RaveAltsHistoryEntry> arrEntries = RaveAltsClient.ParseHistory(arrJson);
        Assert(arrEntries.Count == 1 && arrEntries[0].OrderId == "arr-1" && arrEntries[0].IsValidating);
        Assert(RaveAltsClient.FormatCredits(arrEntries[0].CreditsRemoved) == "12.5");
        Assert(RaveAltsClient.ParseHistory(Parse("{}")).Count == 0);

        var list = new List<RaveAltsHistoryEntry>
        {
            new("old-1", "unban_cookies", "success", 1, 25, 0, 0, "", null),
            new("new-2", "unban_cookies", "validating", 1, 25, 0, 0, "", null)
        };
        Assert(RaveAltsClient.FindOrder(list, "new-2")!.OrderId == "new-2");
        Assert(RaveAltsClient.FindOrder(list, "missing-3") == null);
        Assert(RaveAltsClient.FindOrder(list, "")!.OrderId == "old-1");
    }

    private static void TestRaveAltsErrors()
    {
        Assert(RaveAltsClient.MapError("invalid_api_key", "Invalid API key", 200).TranslationKey == "ias.error.ravealts.invalidKey");
        Assert(RaveAltsClient.MapError("rate_limited", "Too many", 200).TranslationKey == "ias.error.ravealts.rateLimited");
        Assert(RaveAltsClient.MapError("invalid_input", "Bad", 200).TranslationKey == "ias.error.ravealts.invalidInput");
        Assert(RaveAltsClient.MapError("insufficient_balance", "No credits", 200).TranslationKey == "ias.error.ravealts.insufficientBalance");
        Assert(RaveAltsClient.MapError("out_of_stock", "Empty", 200).TranslationKey == "ias.error.ravealts.outOfStock");
        Assert(RaveAltsClient.MapError("not_found", "Missing", 200).TranslationKey == "ias.error.ravealts.notFound");
        Assert(RaveAltsClient.MapError("internal_error", "Boom", 200).TranslationKey == "ias.error.ravealts.internalError");

        JsonElement bodyErr = Parse("""{"status":"error","error_type":"insufficient_balance","message":"Not enough credits"}""");
        RaveAltsException? caught = null;
        try { RaveAltsClient.ParsePurchaseResult(bodyErr); }
        catch (RaveAltsException ex) { caught = ex; }
        Assert(caught != null && caught.ErrorType == "insufficient_balance"
            && caught.TranslationKey == "ias.error.ravealts.insufficientBalance");

        RaveAltsClient.CheckBodyError(Parse("""{"success":1}"""), 200);
        AssertThrows<RaveAltsException>(() =>
            RaveAltsClient.CheckBodyError(Parse("""{"success":false,"error":"API not found"}"""), 200));
        AssertThrows<RaveAltsException>(() =>
            RaveAltsClient.CheckBodyError(Parse("""{"error":"Something failed"}"""), 200));
    }

    private static void TestRaveAltsPayloads()
    {
        string rawTriple = "user@example.com:pass123:eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiIxMjMifQ.sig";
        Assert(RaveAltsClient.LooksLikeImportablePayload(rawTriple));
        Assert(RaveAltsClient.ExtractRawImportPayload(rawTriple) == "eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiIxMjMifQ.sig");

        string colonPass = "user@example.com:pa:ss:word:M.C512_BAY.0.U.MsaArtifacts.FAKE-TOKEN-12345678901234567890";
        Assert(RaveAltsClient.LooksLikeImportablePayload(colonPass));
        Assert(RaveAltsClient.ExtractRawImportPayload(colonPass) == "M.C512_BAY.0.U.MsaArtifacts.FAKE-TOKEN-12345678901234567890");
        Assert(!RaveAltsClient.LooksLikeImportablePayload("user@example.com:justapassword"));

        var malformed = new RaveAltsAccount(RaveAltsAccount.Format.EmailPass, "user@example.com:leakedPass", "", "", "", "", "");
        Assert(malformed.SafeLabel() == "user@example.com");
        Assert(malformed.CredentialLine() == "user@example.com:leakedPass");
        var leadingColon = new RaveAltsAccount(RaveAltsAccount.Format.EmailPass, ":leakedPass", "", "", "", "", "");
        Assert(leadingColon.SafeLabel() == "account");
    }

    private static void TestRaveAltsFormatting()
    {
        Assert(RaveAltsClient.FormatCredits(500.0) == "500");
        Assert(RaveAltsClient.FormatCredits(12.5) == "12.5");
        Assert(RaveAltsClient.FormatCredits(12.75) == "12.75");
        Assert(RaveAltsClient.FormatAccountType("donutsmp_50m") == "DonutSMP 50M");
        Assert(RaveAltsClient.FormatAccountType("hypixel_unban") == "Hypixel Unban");
        Assert(RaveAltsClient.MaskApiKey("abcdefg") == "******");
        Assert(RaveAltsClient.MaskApiKey("rave_key_123456789") == "rav...789");

        using var client = new RaveAltsClient("dummy-key");
        AssertThrows<ArgumentOutOfRangeException>(() => client.PurchaseAsync("unban_cookies", 0).GetAwaiter().GetResult());
        AssertThrows<ArgumentOutOfRangeException>(() => client.PurchaseAsync("unban_cookies", 11).GetAwaiter().GetResult());
    }

    private static void TestRaveAltsHttpCompatibility()
    {
        string seenKey = "";
        string seenScheme = "";
        string seenAccountDataBody = "";
        var handler = new RecordingHandler(async request =>
        {
            string path = request.RequestUri!.PathAndQuery;
            if (request.Method == HttpMethod.Get && path == "/alts/stock")
                return Json("""{"status":"success","stock":{"unban_cookies":2}}""");
            if (request.Method == HttpMethod.Get && path == "/alts/key-info")
            {
                seenScheme = request.Headers.Authorization?.Scheme ?? "";
                seenKey = request.Headers.Authorization?.Parameter ?? "";
                return Json("""{"status":"success","available_credits":25,"request_summary":{"key_checked":"rave-secret-key","timestamp":1}}""");
            }
            if (request.Method == HttpMethod.Post && path == "/alts/purchase")
            {
                seenScheme = request.Headers.Authorization?.Scheme ?? "";
                seenKey = request.Headers.Authorization?.Parameter ?? "";
                string body = await request.Content!.ReadAsStringAsync();
                using JsonDocument bodyDoc = JsonDocument.Parse(body);
                JsonElement userReq = bodyDoc.RootElement.GetProperty("user_request");
                Assert(userReq.GetProperty("account_type").GetString() == "unban_cookies");
                Assert(userReq.GetProperty("amount").GetInt32() == 2);
                return Json("""{"status":"success","request_summary":{"order_id":"o1","account_type":"unban_cookies","amount":2,"credits_removed":10,"refunded":0},"accounts":[]}""");
            }
            if (request.Method == HttpMethod.Get && path == "/alts/history?limit=5")
                return Json("""{"status":"success","history":[]}""");
            if (request.Method == HttpMethod.Post && path == "/alts/purchase/get-account-data")
            {
                seenAccountDataBody = await request.Content!.ReadAsStringAsync();
                return Json("""{"status":"error","error_type":"not_found","message":"No cached data"}""");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var noKey = new RaveAltsClient("", "https://ravealts.com/alts", handler);
        RaveAltsStock stock = noKey.GetStockAsync().GetAwaiter().GetResult();
        Assert(stock.TotalCount() == 2);
        Assert(handler.Requests[0].Headers.Authorization == null);

        using var client = new RaveAltsClient("rave-secret-key", "https://ravealts.com/alts", handler);
        RaveAltsKeyInfo info = client.GetKeyInfoAsync().GetAwaiter().GetResult();
        Assert(seenScheme == "Bearer" && seenKey == "rave-secret-key" && info.AvailableCredits == 25);
        Assert(info.KeyMasked == "rav...key" && !info.KeyMasked.Contains("rave-secret-key"));
        Assert(!info.ToString().Contains("rave-secret-key"));
        RaveAltsPurchaseResult purchase = client.PurchaseAsync("unban_cookies", 2).GetAwaiter().GetResult();
        Assert(purchase.OrderId == "o1" && purchase.Accounts.Count == 0);
        Assert(client.GetHistoryAsync(5).GetAwaiter().GetResult().Count == 0);

        RaveAltsException? notFound = null;
        try { client.GetAccountDataAsync("missing@example.com").GetAwaiter().GetResult(); }
        catch (RaveAltsException ex) { notFound = ex; }
        Assert(notFound?.ErrorType == "not_found");
        Assert(seenAccountDataBody.Contains("missing@example.com"));

        // Network failure messages and inner exceptions must never expose the API key.
        var failing = new RecordingHandler(_ => throw new HttpRequestException("outer error",
            new InvalidOperationException("inner rave-secret-key")));
        using var failingClient = new RaveAltsClient("rave-secret-key", "https://ravealts.com/alts", failing);
        RaveAltsException? network = null;
        try { failingClient.GetKeyInfoAsync().GetAwaiter().GetResult(); }
        catch (RaveAltsException ex) { network = ex; }
        Assert(network != null && network.TranslationKey == "ias.error.ravealts.network");
        Assert(!network!.ToString().Contains("rave-secret-key"));
    }

    private static void TestRaveAltsCancellationAndScrubbing()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var slow = new RecordingHandler(_ => Task.FromCanceled<HttpResponseMessage>(cts.Token));
        using var client = new RaveAltsClient("rave-secret-key", "https://ravealts.com/alts", slow);
        AssertThrows<OperationCanceledException>(() => client.GetHistoryAsync(5, cts.Token).GetAwaiter().GetResult());

        var echoing = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"status":"error","error_type":"invalid_input","message":"bad rave-secret-key M.C512_SECRET_TOKEN"}""",
                Encoding.UTF8, "application/json")
        }));
        using var echoClient = new RaveAltsClient("rave-secret-key", "https://ravealts.com/alts", echoing);
        RaveAltsException? echoed = null;
        try { echoClient.GetKeyInfoAsync().GetAwaiter().GetResult(); }
        catch (RaveAltsException ex) { echoed = ex; }
        Assert(echoed != null);
        Assert(!echoed!.ToString().Contains("rave-secret-key"));
        Assert(!echoed.ToString().Contains("M.C512_SECRET_TOKEN"));
        Assert(!ProviderStatus.FromThrowable(echoed, echoed.TranslationKey, echoed.Args).Describe().Contains("rave-secret-key"));
    }

    private static void TestLocaltsErrorsAndPagination()
    {
        int pagesRequested = 0;
        var handler = new RecordingHandler(request =>
        {
            string path = request.RequestUri!.PathAndQuery;
            if (path == "/v1/orders?page=0&size=100")
            {
                pagesRequested++;
                return Task.FromResult(Json("""{"success":true,"orders":[{"id":"o1","productId":"p1","productType":"Text","timestamp":1}],"page":0,"size":1,"totalPages":2,"totalElements":2}"""));
            }
            if (path == "/v1/orders?page=1&size=100")
            {
                pagesRequested++;
                return Task.FromResult(Json("""{"success":true,"orders":[{"id":"o2","productId":"p1","productType":"Text","timestamp":2}],"page":1,"size":1,"totalPages":2,"totalElements":2}"""));
            }
            if (path == "/v1/me")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        });

        using var client = new LocaltsClient("key", "https://localts.store/v1", handler);
        List<LocaltsOrderSummary> all = client.ListAllOrdersAsync().GetAwaiter().GetResult();
        Assert(all.Count == 2 && pagesRequested == 2);

        LocaltsException? unauth = null;
        try { client.GetMeAsync().GetAwaiter().GetResult(); }
        catch (LocaltsException ex) { unauth = ex; }
        Assert(unauth?.TranslationKey == "ias.error.localts.unauthorized");

        // Missing proof file should fail fast rather than silently submitting without proof.
        string missingPath = Path.Combine(Path.GetTempPath(), "nonexistent-proof-" + Guid.NewGuid().ToString("N") + ".png");
        AssertThrows<LocaltsException>(() =>
            client.RequestReplacementAsync("o1", "broken", 1, null, new[] { missingPath }).GetAwaiter().GetResult());
    }

    private static void TestAppSettingsStore()
    {
        string dir = Path.Combine(Path.GetTempPath(), "lunar-settings-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AppSettingsStore(dir);
            var original = new AppSettings
            {
                MinimizeToTray = false,
                ShowCosmeticsTab = true,
                LocaltsApiKey = "localts-test-key-123",
                RaveAltsApiKey = "ravealts-test-key-456"
            };
            store.Save(original);
            Assert(original.LocaltsApiKey == "localts-test-key-123");
            AppSettings loaded = store.Load();
            Assert(!loaded.MinimizeToTray);
            Assert(loaded.ShowCosmeticsTab);
            Assert(loaded.LocaltsApiKey == "localts-test-key-123");
            Assert(loaded.RaveAltsApiKey == "ravealts-test-key-456");

            // Unreadable dpapi blobs must never leak ciphertext back as an API key.
            Assert(SecretProtection.Unprotect("dpapi:v1:not-valid-base64!!!", "test") == "");
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestProviderPayloadParsing()
    {
        string refresh = "M.C512_BAY.0.U.MsaArtifacts.FAKE-TEST-REFRESH-TOKEN-12345678901234567890";
        ParsedCookies triple = CookieParser.FromText("user@example.com:pa:ss:word:" + refresh);
        Assert(triple.RefreshToken == refresh);
        ParsedCookies prefixed = CookieParser.FromText("MCToken " + refresh);
        Assert(prefixed.RefreshToken == refresh);
        ParsedCookies bearer = CookieParser.FromText("Bearer " + refresh);
        Assert(bearer.RefreshToken == refresh);
        ParsedCookies zero = CookieParser.FromText("0." + new string('A', 50));
        Assert(zero.RefreshToken.StartsWith("0."));
        ParsedCookies json = CookieParser.FromText("{\"mcToken\":\"" + refresh + "\"}");
        Assert(json.RefreshToken == refresh);

        string jwt = "eyJhbGciOiJSUzI1NiJ9.eyJ4dWlkIjoiMSIsInByb2ZpbGVzIjp7Im1jIjoiYzgxMmE1NjQtYTlkYS00MzdmLWEzM2MtYTMyNzYwZTMxNTZmIn0sInBmZCI6W3sidHlwZSI6Im1jIiwiaWQiOiJjODEyYTU2NC1hOWRhLTQzN2YtYTMzYy1hMzI3NjBlMzE1NmYiLCJuYW1lIjoiU2FtcGxlUGxheWVyIn1dfQ.sig";
        var emailPassToken = new RaveAltsAccount(RaveAltsAccount.Format.EmailPassToken,
            "user@example.com", "secret", jwt, "", "", "");
        string? importPayload = emailPassToken.ImportPayload();
        Assert(importPayload == jwt);
        ParsedCookies parsedJwt = CookieParser.FromText(importPayload!);
        Assert(parsedJwt.AccessToken == jwt);

        var rawCookie = new RaveAltsAccount(RaveAltsAccount.Format.Raw, "", "", "", "", "",
            "login.live.com\tFALSE\t/\tTRUE\t3784011825\t__Host-MSAAUTHP\t11-M.C000_FAKE");
        string? rawPayload = rawCookie.ImportPayload();
        Assert(rawPayload != null);
        ParsedCookies parsedCookie = CookieParser.FromText(rawPayload!);
        Assert(parsedCookie.Cookies.Count == 1);
    }

    private static JsonElement Parse(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static void Assert(bool condition)
    {
        if (!condition)
            throw new InvalidOperationException("Assertion failed.");
    }

    private static void AssertThrows<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _handler;

        public RecordingHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) => _handler = handler;

        public List<HttpRequestMessage> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            try
            {
                return await _handler(request).ConfigureAwait(false);
            }
            catch
            {
                throw;
            }
        }
    }
}
