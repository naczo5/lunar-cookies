using LunarCookies.Core;
using System.Text.Json;

string testRoot = Directory.CreateTempSubdirectory("LunarCookiesTests-").FullName;
var tests = new (string Name, Action Run)[]
{
    ("Name-change responses distinguish unavailable from missing", () =>
    {
        Assert(ProfileManager.ReadNameEligibility("""{"nameChangeAllowed":true}"""));
        Assert(!ProfileManager.ReadNameEligibility("""{"nameChangeAllowed":false}"""));
        AssertThrows<InvalidDataException>(() => ProfileManager.ReadNameEligibility("{}"));
    }),
    ("Offline rename cannot merge saved profiles", () =>
    {
        var store = new AccountStore(Path.Combine(testRoot, "rename"));
        store.AddProfiles(ProfileImport.ReadText("FirstPlayer\nSecondPlayer"));
        var first = store.Accounts.First();
        AssertThrows<ArgumentException>(() => ProfileManager.ChangeNameAsync(first, "SecondPlayer", store).GetAwaiter().GetResult());
        Assert(first.Name == "FirstPlayer");
    }),
    ("Microsoft browser registration and invalid client ID", () =>
    {
        Assert(!MicrosoftSignIn.IsAvailable); // The test assembly ships without an application ID.
        Assert(MicrosoftSignIn.NormalizeClientId(null) == null);
        Assert(MicrosoftSignIn.NormalizeClientId(Guid.Empty.ToString()) == null);
        Assert(MicrosoftSignIn.NormalizeClientId("invalid") == null);
        AssertThrows<InvalidOperationException>(() => MicrosoftSignIn.CreateClient("invalid"));
        Assert(MicrosoftSignIn.NormalizeClientId("0123456789ABCDEF8011223344556677")
            == "01234567-89ab-cdef-8011-223344556677");
        var client = MicrosoftSignIn.CreateClient("12345678-1234-5678-1234-567812345678");
        Assert(client.AppConfig.RedirectUri.TrimEnd('/') == "http://localhost");
        Assert(client.Authority.Contains("consumers", StringComparison.OrdinalIgnoreCase));
    }),
    ("Offline, online and renamed profiles match only by kind and UUID", () =>
    {
        string dir = Path.Combine(testRoot, "collision");
        var store = new AccountStore(dir);
        string offlineId = OfflineAccount.ComputeOfflineUuid("SameName");
        var offline = store.Upsert(new MinecraftProfile("SameName", offlineId, "0"), "offline");
        const string id = "0123456789abcdef8011223344556677";
        var first = store.Upsert(new MinecraftProfile("SameName", id, "sample", "test-refresh"), "localts");
        var second = store.Upsert(new MinecraftProfile("SAMENAME", "22222222222242228222222222222222", "test"), "token");
        Assert(store.Accounts.Count == 3 && !second.HasRefresh && offline.IsOffline);
        var renamed = store.Upsert(new MinecraftProfile("Renamed", "01234567-89AB-CDEF-8011-223344556677", "test"), "token");
        Assert(renamed.Id == first.Id && renamed.HasRefresh);
        AssertThrows<InvalidOperationException>(() => store.UpdateTokens(first, new MinecraftProfile("Other", second.Uuid, "test")));
        Assert(new AccountStore(dir).Accounts.Count == 3);
        var signedIn = store.Upsert(new MinecraftProfile("Renamed", id, "interactive"), "microsoft");
        Assert(!signedIn.HasRefresh && signedIn.SourceLabel == "Microsoft" && signedIn.Id == first.Id);
    }),
    ("Profile search and bulk removal survive reload", () =>
    {
        string dir = Path.Combine(testRoot, "search");
        var store = new AccountStore(dir);
        store.AddProfiles(ProfileImport.ReadText("Alpha\nBeta\nGamma,01234567-89ab-cdef-8011-223344556677"));
        Assert(store.Accounts.Count(a => a.Matches("  aLP ")) == 1);
        Assert(store.Accounts.Single(a => a.Matches("0123456789AB")).NeedsSignIn);
        Assert(store.Accounts.Count(a => a.Matches("offline")) == 2);
        Assert(store.RemoveMany(store.Accounts.Where(a => a.IsOffline).Select(a => a.Id)) == 2);
        Assert(new AccountStore(dir).Accounts.Single().Name == "Gamma");
    }),
    ("CookieIAS Java binary reads identity only, including legacy metadata", () =>
    {
        // Java DataOutputStream over DeflaterOutputStream. Offline v1/v2, Microsoft v1/v4 and offline v4.
        byte[] fixture = Convert.FromBase64String("eJxjYGXgy0wstspPS8vJzEuNLzNkYA9JLS7xz0tFkzCCSISU5zMyQACMZmIQAKnMzUwuyi/OTysBGsLIqOya3rn67PsGQSVjl9C0cgbOgNSi4vw8kLnsxdmZBbq5qRjaTKAGMrBAaVaYNqCtCG0MjIkMjEkMjMloLjRh4AS7MKMoFaiIBag8j4EBAAQ+PEo=");
        var entries = ProfileImport.ReadMod(new MemoryStream(fixture));
        Assert(entries.Select(e => e.Name).SequenceEqual(new[] { "TestOne", "TestTwo", "PersonOne", "PersonTwo", "TestThree" }));
        Assert(entries.Count(e => e.Offline) == 3 && entries[2].Uuid == "0123456789abcdef8011223344556677");
        string dir = Path.Combine(testRoot, "ias");
        var store = new AccountStore(dir);
        Assert(store.AddProfiles(entries) == 5 && store.AddProfiles(entries) == 0);
        Assert(new AccountStore(dir).Accounts.Count(a => a.NeedsSignIn) == 2);
        Assert(!File.ReadAllText(Path.Combine(dir, "accounts.json")).Contains("skip-me"));
        AssertThrows<EndOfStreamException>(() => ProfileImport.ReadMod(new MemoryStream(fixture[..50])));
    }),
    ("Metadata import cannot replace a signed-in account", () =>
    {
        var store = new AccountStore(Path.Combine(testRoot, "metadata"));
        const string id = "0123456789abcdef8011223344556677";
        var existing = store.Upsert(new MinecraftProfile("Original", id, "synthetic"), "microsoft");
        var entries = ProfileImport.ReadText("""
            {"profiles":[{"name":"Different","uuid":"0123456789abcdef8011223344556677","accessToken":"ignored"},
            {"name":"Other","source":"offline","uuid":"ignored"},"Third"]}
            """);
        Assert(store.AddProfiles(entries) == 2 && existing.Name == "Original" && existing.AccessToken == "synthetic");
        Assert(store.Accounts[1].Uuid == OfflineAccount.ComputeOfflineUuid("Other").Replace("-", ""));
        AssertThrows<InvalidDataException>(() => ProfileImport.ReadText("""{"name":"Person","source":"microsoft"}"""));
        AssertThrows<InvalidDataException>(() => ProfileImport.ReadText("Fine\ninvalid name"));
        AssertThrows<InvalidDataException>(() => ProfileImport.ReadText("Name,invalid"));
    }),
    ("Folder import isolates invalid files and skips subfolders", () =>
    {
        string dir = Path.Combine(testRoot, "folder");
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        string names = Path.Combine(dir, "names.txt");
        File.WriteAllText(names, "First\nSecond");
        File.WriteAllText(Path.Combine(dir, "sub", "ignored.txt"), "Other");
        File.WriteAllText(Path.Combine(dir, "bad.json"), "{bad");
        File.WriteAllText(Path.Combine(dir, "list.csv"), "name,uuid\nOnline,0123456789abcdef8011223344556677");
        var batch = ProfileImport.ReadBatch(new[] { dir, names }, CancellationToken.None);
        Assert(batch.Profiles.Count == 3 && batch.Rejected == 1);
    }),
    ("Damaged account store cannot be overwritten by import", () =>
    {
        string dir = Path.Combine(testRoot, "invalid");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "accounts.json");
        File.WriteAllText(path, "[broken");
        var store = new AccountStore(dir);
        AssertThrows<IOException>(() => store.AddProfiles(ProfileImport.ReadText("Example")));
        Assert(File.ReadAllText(path) == "[broken" && store.Accounts.Count == 0);
    }),
    ("OneLauncher Java executables", () =>
    {
        foreach (string game in new[] { "java", "javaw", "java-legacygl", "JAVAW-LEGACYGL" })
            Assert(ProcessFinder.IsJavaExecutable(game));
        foreach (string other in new[] { "OneClient", "oneclient_app", "OneLauncher", "javaw-helper" })
            Assert(!ProcessFinder.IsJavaExecutable(other));
    }),
    ("OneClient game titles", () =>
    {
        Assert(ProcessFinder.IsGameTitle("OneClient 2.16.1 - Minecraft 26.4.1"));
        Assert(ProcessFinder.IsGameTitle("OneClient 2.16.1"));
        Assert(ProcessFinder.IsGameTitle("OneClient 2.16.1-beta.1"));
        Assert(ProcessFinder.IsGameTitle("OneClient 2.16.1 - Multiplayer"));
        Assert(ProcessFinder.IsGameTitle("OneClient 2.16.1*"));
        Assert(ProcessFinder.IsGameTitle("OneClient"));
        Assert(ProcessFinder.IsGameTitle("Minecraft 1.8.9"));
        Assert(ProcessFinder.IsGameTitle("Lunar Client"));
        Assert(!ProcessFinder.IsGameTitle("OneClient Launcher"));
        Assert(!ProcessFinder.IsGameTitle("OneClient notes - IDE"));
        Assert(!ProcessFinder.IsGameTitle(""));
        Assert(!ProcessFinder.IsGameTitle(null));
    }),
    ("CookieParser protects cookie headers, validates JSON JWTs and avoids truncation", () =>
    {
        // Cookie header with "localts" in email must stay a cookie header, not slice __Host-MSAAUTHP.
        ParsedCookies header = CookieParser.FromText(
            "MSPPre=localts123%40outlook.com; __Host-MSAAUTHP=11-M.C508_BL2.0.U.FAKE1234567890; uaid=abc");
        Assert(header.Cookies.Count == 3 && string.IsNullOrEmpty(header.RefreshToken));

        // JSON mcToken with non-Minecraft eyJ JWT must be rejected.
        AssertThrows<CookieAuthException>(() =>
            CookieParser.FromText("""{"mcToken":"eyJhbGciOiJub25lIn0.eyJmb28iOiJiYXIifQ.sig"}"""));

        // Non-mcToken JSON refresh wrapper should parse cleanly without trailing quote/brace.
        string refresh = "M.C512_BAY.0.U.MsaArtifacts.FAKE-TOKEN-12345678901234567890";
        Assert(CookieParser.FromText("{\"refreshToken\":\"" + refresh + "\"}").RefreshToken == refresh);

        // MCA token with key= prefix should not be intercepted as a cookie header.
        string mca = FakeMcaJwt("2533274909086470", "c812a564-a9da-437f-a33c-a32760e3156f", "Sv2Void7vh");
        Assert(CookieParser.FromText("token=" + mca).AccessToken == mca);

        // Short M.C / prose with 0. must not be accepted as refresh tokens.
        AssertThrows<CookieAuthException>(() => CookieParser.FromText("M.C"));
        AssertThrows<CookieAuthException>(() =>
            CookieParser.FromText("0. Follow these instructions to export your cookies from the browser"));

        // Username containing "localts" still extracts refresh token.
        Assert(CookieParser.FromText("localts_user:" + refresh).RefreshToken == refresh);

        // Earlier short M. or 0. in note must not mask a real token later in the text.
        string zeroToken = "0." + new string('Z', 50);
        Assert(CookieParser.FromText("Note v2.0.1 by M.Smith: " + zeroToken).RefreshToken == zeroToken);
    }),
    ("ProfileImport handles Lunar object maps, non-string JSON ids, multi-field offline and CSV quotes", () =>
    {
        var lunar = ProfileImport.ReadText("""
            {"accounts":{"local1":{"minecraftProfile":{"id":"01234567-89ab-cdef-8011-223344556677","name":"LunarUser"}}}}
            """);
        Assert(lunar.Count == 1 && !lunar[0].Offline && lunar[0].Name == "LunarUser");

        var extra = ProfileImport.ReadText("""[{"name":"CrackedOne","note":"alt","id":42}]""");
        Assert(extra.Count == 1 && extra[0].Offline && extra[0].Name == "CrackedOne");

        var csv = ProfileImport.ReadText("name, uuid\n\"Steve\",\n\"Alex\",\"01234567-89ab-cdef-8011-223344556677\"");
        Assert(csv.Count == 2 && csv[0].Offline && !csv[1].Offline);
    }),
    ("AccountStore LoadFailed, UpdateTokens rollback/detached ref and expired Microsoft NeedsSignIn", () =>
    {
        string brokenDir = Path.Combine(testRoot, "broken-flag");
        Directory.CreateDirectory(brokenDir);
        File.WriteAllText(Path.Combine(brokenDir, "accounts.json"), "{bad");
        var brokenStore = new AccountStore(brokenDir);
        Assert(brokenStore.LoadFailed);

        string dir = Path.Combine(testRoot, "expired-ms");
        var store = new AccountStore(dir);
        string expiredJwt = FakeJwt(("xuid", "1"), ("exp", "1000000000"));
        var ms = store.Upsert(new MinecraftProfile("OldSession", "0123456789abcdef8011223344556677", expiredJwt), "microsoft");
        Assert(ms.IsSessionExpired && ms.NeedsSignIn && ms.SourceLabel == "Microsoft (expired)");

        // Detached reference after Upsert still updates persisted entry cleanly.
        var fresh = store.Upsert(new MinecraftProfile("OldSession", "0123456789abcdef8011223344556677", "token-1"), "microsoft");
        store.UpdateTokens(ms, new MinecraftProfile("NewName", "0123456789abcdef8011223344556677", "token-2"));
        Assert(new AccountStore(dir).Accounts.Single().AccessToken == "token-2");
        Assert(fresh.Id == ms.Id);
    }),
    ("Localts labeled token", () =>
    {
        ParsedCookies parsed = CookieParser.FromText(
            "0123456789abcdef0123456789ab\nexample:M.Csynthetic-token");
        Assert(parsed.RefreshToken == "M.Csynthetic-token");
        Assert(parsed.Cookies.Count == 0);
    }),
    ("Localts bare token", () =>
    {
        ParsedCookies parsed = CookieParser.FromText("M.Csynthetic-token");
        Assert(parsed.RefreshToken == "M.Csynthetic-token");
    }),
    ("Seven-field Netscape export", () =>
    {
        ParsedCookies parsed = CookieParser.FromText(
            ".login.live.com\tTRUE\t/\tTRUE\t1999999999\tJSH\tvalue\n" +
            "login.live.com\tFALSE\t/\tTRUE\t1999999999\t__Host-MSAAUTHP\tauth-value\n");
        Assert(parsed.Cookies.Count == 2);
        Assert(parsed.ToSisuCookieHeader().Contains("__Host-MSAAUTHP=auth-value"));
    }),
    ("Netscape HTTP-only prefix", () =>
    {
        ParsedCookies parsed = CookieParser.FromText(
            "# Netscape HTTP Cookie File\n" +
            "#HttpOnly_login.live.com\tFALSE\t/\tTRUE\t1999999999\t__Host-MSAAUTHP\tauth-value\n");
        Assert(parsed.Cookies.Count == 1);
        Assert(parsed.Cookies.Values.Single().Domain == "login.live.com");
    }),
    ("Space-separated Netscape export", () =>
    {
        ParsedCookies parsed = CookieParser.FromText(
            "login.live.com FALSE / TRUE 1999999999 __Host-MSAAUTH auth-value");
        Assert(parsed.Cookies.Count == 1);
    }),
    ("Cookie header", () =>
    {
        ParsedCookies parsed = CookieParser.FromText(
            "__Host-MSAAUTH=one; __Host-MSAAUTHP=two; other=three");
        Assert(parsed.Cookies.Count == 3);
    }),
    ("Reject missing authentication cookie", () =>
    {
        AssertThrows<CookieAuthException>(() =>
            CookieParser.FromText("ordinary=value; second=value"));
    }),
    ("Reject garbage", () =>
    {
        AssertThrows<CookieAuthException>(() =>
            CookieParser.FromText("not a supported account format"));
    }),
    ("Minecraft access token (bare MCA JWT)", () =>
    {
        string jwt = FakeMcaJwt("2533274909086470", "c812a564-a9da-437f-a33c-a32760e3156f", "Sv2Void7vh");
        ParsedCookies parsed = CookieParser.FromText(jwt);
        Assert(string.IsNullOrWhiteSpace(parsed.RefreshToken));
        Assert(parsed.Cookies.Count == 0);
        Assert(parsed.AccessToken == jwt);
    }),
    ("Minecraft access token with Bearer prefix and JSON wrapper", () =>
    {
        string jwt = FakeMcaJwt("2533274909086470", "c812a564-a9da-437f-a33c-a32760e3156f", "Sv2Void7vh");
        ParsedCookies bearer = CookieParser.FromText("Bearer " + jwt);
        Assert(bearer.AccessToken == jwt);
        ParsedCookies json = CookieParser.FromText("{\"mcToken\":\"" + jwt + "\"}");
        Assert(json.AccessToken == jwt);
    }),
    ("Reject JWT without Minecraft profile", () =>
    {
        string jwt = FakeJwt(("xuid", "2535443995591896"), ("exp", "1786969129"));
        AssertThrows<CookieAuthException>(() => CookieParser.FromText(jwt));
    }),
    ("Server address host only", () =>
    {
        Assert(MinecraftServerAddress.TryParse("play.hypixel.net", out MinecraftServerAddress parsed));
        Assert(parsed.Host == "play.hypixel.net");
        Assert(parsed.Port == 25565);
        Assert(!parsed.PortSpecified);
    }),
    ("Server address with port", () =>
    {
        Assert(MinecraftServerAddress.TryParse("mc.example.com:25566", out MinecraftServerAddress parsed));
        Assert(parsed.Host == "mc.example.com" && parsed.Port == 25566 && parsed.PortSpecified);
    }),
    ("Server address IPv6", () =>
    {
        Assert(MinecraftServerAddress.TryParse("[::1]:25565", out MinecraftServerAddress parsed));
        Assert(parsed.Host == "::1" && parsed.Port == 25565);
    }),
    ("Reject invalid server port", () =>
    {
        Assert(!MinecraftServerAddress.TryParse("example.com:0", out _));
        Assert(!MinecraftServerAddress.TryParse("example.com:70000", out _));
        Assert(!MinecraftServerAddress.TryParse("", out _));
    }),
    ("Flatten MOTD extra components", () =>
    {
        using JsonDocument doc = JsonDocument.Parse(
            """{"text":"Hello ","extra":[{"text":"§aWorld"}]}""");
        Assert(ServerPing.FlattenMotd(doc.RootElement) == "Hello World");
    }),
    ("Parse server list ping status", () =>
    {
        ServerPingResult result = ServerPing.ParseStatus(
            """{"version":{"name":"1.21.4"},"players":{"max":100,"online":12},"description":{"text":"Test"}}""",
            42);
        Assert(result.Online && result.LatencyMs == 42);
        Assert(result.OnlinePlayers == 12 && result.MaxPlayers == 100);
        Assert(result.Description == "Test");
        Assert(result.PlayersLabel == "12/100");
    }),
    ("Lunar accounts.json upsert preserves other accounts", () =>
    {
        string path = Path.Combine(Path.GetTempPath(), $"lunar-cookies-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{"accounts":{"keep-me":{"username":"Other"}},"mojangClientToken":"keep"}""");
            var manager = new LunarAccountManager(path);
            string token = FakeJwt(("xuid", "2535443995591896"), ("exp", "1786969129"));
            LunarAccountWriteResult result = manager.Upsert(
                "Player", "12345678123456781234567812345678", token, "M.Crefresh", setActive: true);
            Assert(result.Success);
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            Assert(doc.RootElement.GetProperty("mojangClientToken").GetString() == "keep");
            Assert(doc.RootElement.GetProperty("accounts").TryGetProperty("keep-me", out _));
            JsonElement written = doc.RootElement.GetProperty("accounts")
                .GetProperty("12345678123456781234567812345678");
            Assert(written.GetProperty("accessToken").GetString() == token);
            Assert(written.GetProperty("refreshToken").GetString() == "M.Crefresh");
            Assert(written.GetProperty("remoteId").GetString() == "2535443995591896");
            Assert(written.GetProperty("localId").GetString() == "12345678123456781234567812345678");
            Assert(written.GetProperty("username").GetString() == "Player");
            Assert(written.GetProperty("minecraftProfile").GetProperty("name").GetString() == "Player");
            Assert(doc.RootElement.GetProperty("activeAccountLocalId").GetString()
                == "12345678123456781234567812345678");
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }),
    ("Lunar JWT claim helpers", () =>
    {
        string token = FakeJwt(("xuid", "2535443995591896"), ("exp", "1786969129"));
        Assert(LunarAccountManager.TryReadJwtString(token, "xuid") == "2535443995591896");
        Assert(LunarAccountManager.TryReadJwtExpiry(token) == DateTimeOffset.FromUnixTimeSeconds(1786969129));
    }),
    ("Offline UUID matches nameUUIDFromBytes vectors", () =>
    {
        Assert(OfflineAccount.ComputeOfflineUuid("Notch") == "b50ad385-829d-3141-a216-7e7d7539ba7f");
        Assert(OfflineAccount.ComputeOfflineUuid("Player_1") == "914e9094-dd43-376a-a052-b63bf94389aa");
    }),
    ("Offline profile creation", () =>
    {
        Assert(OfflineAccount.TryCreate(" Notch ", out string name, out string uuid, out string error));
        Assert(error == "");
        Assert(name == "Notch");
        Assert(uuid == "b50ad385829d3141a2167e7d7539ba7f");
    }),
    ("Reject invalid cracked usernames", () =>
    {
        foreach (string? bad in new[] { null, "", "  ", "ab", "thisusernameiswaytoolong", "bad name", "bad-name", "pl@yer" })
        {
            Assert(!OfflineAccount.TryCreate(bad, out _, out _, out _));
        }
        Assert(OfflineAccount.IsValidName("okname"));
        Assert(!OfflineAccount.IsValidName(null));
    }),
    ("ProfileManager offline nickname change and UUID recalculation", () =>
    {
        var store = new AccountStore(Path.Combine(testRoot, "settings-rename"));
        var account = new StoredAccount
        {
            Name = "OldPlayer",
            Uuid = OfflineAccount.ComputeOfflineUuid("OldPlayer").Replace("-", ""),
            Source = OfflineAccount.SourceName
        };

        // Offline nickname update should work synchronously via ChangeNameAsync
        ProfileManager.ChangeNameAsync(account, "NewPlayer", store).GetAwaiter().GetResult();
        Assert(account.Name == "NewPlayer");
        Assert(account.Uuid == OfflineAccount.ComputeOfflineUuid("NewPlayer").Replace("-", ""));

        // Reject invalid name
        AssertThrows<ArgumentException>(() =>
            ProfileManager.ChangeNameAsync(account, "no", store).GetAwaiter().GetResult());

        // Reject same name
        AssertThrows<ArgumentException>(() =>
            ProfileManager.ChangeNameAsync(account, "NewPlayer", store).GetAwaiter().GetResult());
    }),
    ("ProfileManager skin PNG validation", () =>
    {
        var store = new AccountStore(Path.Combine(testRoot, "settings-skin"));
        var onlineAccount = new StoredAccount
        {
            Name = "OnlinePlayer",
            Uuid = "12345678123456781234567812345678",
            Source = "localts",
            RefreshToken = "invalid_refresh"
        };

        // Empty bytes
        AssertThrows<ArgumentException>(() =>
            ProfileManager.UploadSkinAsync(onlineAccount, Array.Empty<byte>(), "skin.png", "classic", store).GetAwaiter().GetResult());

        // Non-PNG bytes
        byte[] fakeJpg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46 };
        AssertThrows<ArgumentException>(() =>
            ProfileManager.UploadSkinAsync(onlineAccount, fakeJpg, "skin.png", "classic", store).GetAwaiter().GetResult());
    }),
    ("ProfileManager rejects skin upload for offline accounts", () =>
    {
        var store = new AccountStore(Path.Combine(testRoot, "settings-offline-skin"));
        var cracked = new StoredAccount
        {
            Name = "CrackedPlayer",
            Uuid = OfflineAccount.ComputeOfflineUuid("CrackedPlayer").Replace("-", ""),
            Source = OfflineAccount.SourceName
        };

        byte[] validPngHeader = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D };
        AssertThrows<InvalidOperationException>(() =>
            ProfileManager.UploadSkinAsync(cracked, validPngHeader, "skin.png", "classic", store).GetAwaiter().GetResult());

        AssertThrows<InvalidOperationException>(() =>
            ProfileManager.ResetSkinAsync(cracked, store).GetAwaiter().GetResult());
    })
}.Concat(ProviderClientTests.GetTests()).ToArray();

int failures = 0;
try
{
    foreach ((string name, Action run) in tests)
    {
        try
        {
            run();
            Console.WriteLine($"PASS {name}");
        }
        catch (Exception ex)
        {
            failures++;
            Console.Error.WriteLine($"FAIL {name}: {ex.Message}");
        }
    }

    Console.WriteLine($"{tests.Length - failures}/{tests.Length} tests passed.");
}
finally
{
    if (Directory.Exists(testRoot))
        Directory.Delete(testRoot, recursive: true);
}
return failures == 0 ? 0 : 1;

static void Assert(bool condition)
{
    if (!condition)
        throw new InvalidOperationException("Assertion failed.");
}

static void AssertThrows<TException>(Action action) where TException : Exception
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

static string FakeJwt(params (string Name, string Value)[] claims)
{
    var payload = new System.Text.StringBuilder("{");
    for (int i = 0; i < claims.Length; i++)
    {
        if (i > 0)
            payload.Append(',');
        payload.Append('"').Append(claims[i].Name).Append('"').Append(':');
        if (claims[i].Name == "exp" && long.TryParse(claims[i].Value, out _))
            payload.Append(claims[i].Value);
        else
            payload.Append('"').Append(claims[i].Value).Append('"');
    }
    payload.Append('}');
    return "eyJhbGciOiJub25lIn0." + Base64Url(payload.ToString()) + ".sig";
}

static string FakeMcaJwt(string xuid, string uuid, string name)
{
    string header = Base64Url("{\"kid\":\"049181\",\"alg\":\"RS256\"}");
    string payload = Base64Url(
        "{\"xuid\":\"" + xuid + "\",\"agg\":\"Adult\",\"sub\":\"da307ebc-556f-4b3a-b1ca-864ffdede4b6\"," +
        "\"auth\":\"XBOX\",\"ns\":\"default\",\"roles\":[],\"iss\":\"authentication\"," +
        "\"flags\":[\"multiplayer\"],\"profiles\":{\"mc\":\"" + uuid + "\"}," +
        "\"platform\":\"PC_LAUNCHER\",\"tid\":\"E99B0\"," +
        "\"pfd\":[{\"type\":\"mc\",\"id\":\"" + uuid + "\",\"name\":\"" + name + "\"}]," +
        "\"xid\":\"" + xuid + "\",\"nbf\":1790831105,\"exp\":1790917505,\"iat\":1790831105," +
        "\"aid\":\"00000000-0000-0000-0000-0000402b5328\"}");
    return "eyJ" + header.Substring(3) + "." + payload + ".sig";
}

static string Base64Url(string value)
{
    string encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value));
    return encoded.TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
