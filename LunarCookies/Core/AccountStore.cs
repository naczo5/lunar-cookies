using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LunarCookies.Core;

public sealed class StoredAccount
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Uuid { get; set; } = "";
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public string Source { get; set; } = "unknown";
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastUsedAt { get; set; }

    [JsonIgnore]
    public bool HasRefresh => !string.IsNullOrWhiteSpace(RefreshToken);

    [JsonIgnore]
    public bool IsOffline => string.Equals(Source, OfflineAccount.SourceName, StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsSessionExpired => !IsOffline && !HasRefresh
        && string.Equals(Source, "microsoft", StringComparison.OrdinalIgnoreCase)
        && CookieAuth.IsMcaExpired(AccessToken);

    [JsonIgnore]
    public bool NeedsSignIn => !IsOffline && !HasRefresh
        && (string.IsNullOrWhiteSpace(AccessToken) || IsSessionExpired);

    [JsonIgnore]
    public string SourceLabel => IsOffline ? "Cracked"
        : string.IsNullOrWhiteSpace(AccessToken) && !HasRefresh ? "Profile only"
        : Source.ToLowerInvariant() switch
        {
            "microsoft" => IsSessionExpired ? "Microsoft (expired)" : "Microsoft",
            "token" => "Token",
            "localts" => "Localts",
            "cookie" => "Cookie",
            _ => HasRefresh ? "Localts" : "Online"
        };

    [JsonIgnore]
    public string DisplayLabel => $"{Name} ({SourceLabel}) · {Uuid[..Math.Min(Uuid.Length, 8)]}";

    public bool Matches(string? query)
    {
        string term = (query ?? "").Trim();
        return Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || SourceLabel.Contains(term, StringComparison.OrdinalIgnoreCase)
            || Source.Contains(term, StringComparison.OrdinalIgnoreCase)
            || Uuid.Contains(term, StringComparison.OrdinalIgnoreCase)
            || (term.Replace("-", "") is { Length: > 0 } id
                && Uuid.Replace("-", "").Contains(id, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class AccountStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly object _sync = new();
    private readonly string _path;
    private readonly List<StoredAccount> _accounts = new();
    private bool _loadFailed;

    public AccountStore() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LunarCookies")) {}

    internal AccountStore(string dir)
    {
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "accounts.json");
        Load();
    }

    public IReadOnlyList<StoredAccount> Accounts
    {
        get
        {
            lock (_sync)
                return _accounts.ToList();
        }
    }

    public bool LoadFailed
    {
        get
        {
            lock (_sync)
                return _loadFailed;
        }
    }

    public void Load()
    {
        lock (_sync)
        {
            _accounts.Clear();
            _loadFailed = false;
            if (!File.Exists(_path))
                return;

            try
            {
                string json = File.ReadAllText(_path);
                var list = JsonSerializer.Deserialize<List<StoredAccount>>(json, JsonOptions);
                if (list == null || list.Any(a => a == null || string.IsNullOrWhiteSpace(a.Id)
                        || a.Name == null || a.Uuid == null || a.Source == null)
                    || list.Select(a => a.Id).Distinct().Count() != list.Count)
                    throw new InvalidDataException("Invalid or duplicate account entries.");
                _accounts.AddRange(list);
            }
            catch
            {
                _loadFailed = true;
            }
        }
    }

    public void Save()
    {
        lock (_sync)
            WriteLocked(_accounts);
    }

    public StoredAccount Upsert(MinecraftProfile profile, string source)
    {
        lock (_sync)
        {
            bool offline = string.Equals(source, OfflineAccount.SourceName, StringComparison.OrdinalIgnoreCase);
            int index = _accounts.FindIndex(a => a.IsOffline == offline && SameUuid(a.Uuid, profile.Uuid));
            var existing = index < 0 ? null : _accounts[index];

            // Preserve the login method only for reimports of the same identity.
            bool preserve = existing?.HasRefresh == true
                && !string.Equals(source, "microsoft", StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(profile.RefreshToken);
            var updated = new StoredAccount
            {
                Id = existing?.Id ?? Guid.NewGuid().ToString("N"),
                Name = profile.Name,
                Uuid = profile.Uuid,
                AccessToken = profile.Token,
                RefreshToken = preserve ? existing!.RefreshToken : profile.RefreshToken,
                Source = preserve ? existing!.Source : source,
                AddedAt = existing?.AddedAt ?? DateTimeOffset.UtcNow,
                LastUsedAt = existing?.LastUsedAt
            };
            var next = _accounts.ToList();
            if (existing == null) next.Add(updated);
            else next[index] = updated;
            WriteLocked(next);
            if (existing == null) _accounts.Add(updated);
            else _accounts[index] = updated;
            return updated;
        }
    }

    private static bool SameUuid(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left)
        && !string.IsNullOrWhiteSpace(right)
        && left.Replace("-", "", StringComparison.Ordinal).Equals(
            right.Replace("-", "", StringComparison.Ordinal),
            StringComparison.OrdinalIgnoreCase);

    public void UpdateTokens(StoredAccount account, MinecraftProfile profile)
    {
        if (!SameUuid(account.Uuid, profile.Uuid))
            throw new InvalidOperationException("The signed-in profile has a different UUID. Sign in again with the correct account.");

        lock (_sync)
        {
            int index = _accounts.FindIndex(a => a.Id == account.Id);
            StoredAccount target = index >= 0 ? _accounts[index] : account;
            DateTimeOffset now = DateTimeOffset.UtcNow;
            string nextRefresh = !string.IsNullOrWhiteSpace(profile.RefreshToken)
                ? profile.RefreshToken
                : target.RefreshToken;
            var updated = new StoredAccount
            {
                Id = target.Id,
                Name = profile.Name,
                Uuid = profile.Uuid,
                AccessToken = profile.Token,
                RefreshToken = nextRefresh,
                Source = target.Source,
                AddedAt = target.AddedAt,
                LastUsedAt = now
            };
            var next = _accounts.ToList();
            if (index >= 0) next[index] = updated;
            WriteLocked(next);
            if (index >= 0) _accounts[index] = updated;

            account.Name = updated.Name;
            account.Uuid = updated.Uuid;
            account.AccessToken = updated.AccessToken;
            account.RefreshToken = updated.RefreshToken;
            account.LastUsedAt = updated.LastUsedAt;
        }
    }

    public void UpdateName(StoredAccount account, string newName, string? newUuid = null)
    {
        lock (_sync)
        {
            int index = _accounts.FindIndex(a => a.Id == account.Id);
            StoredAccount target = index >= 0 ? _accounts[index] : account;
            var updated = new StoredAccount
            {
                Id = target.Id,
                Name = newName,
                Uuid = newUuid ?? target.Uuid,
                AccessToken = target.AccessToken,
                RefreshToken = target.RefreshToken,
                Source = target.Source,
                AddedAt = target.AddedAt,
                LastUsedAt = target.LastUsedAt
            };
            var next = _accounts.ToList();
            if (index >= 0) next[index] = updated;
            WriteLocked(next);
            if (index >= 0) _accounts[index] = updated;

            account.Name = updated.Name;
            account.Uuid = updated.Uuid;
        }
    }

    private void WriteLocked(List<StoredAccount> accounts)
    {
        if (_loadFailed)
            throw new IOException("Unable to load saved accounts. Restore the account file before making changes.");
        string temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(accounts, JsonOptions));
            File.Move(temp, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                try { File.Delete(temp); } catch { }
            }
        }
    }

    // Profile-list imports never replace an existing login or modify another profile.
    internal int AddProfiles(IEnumerable<ProfileIdentity> profiles)
    {
        lock (_sync)
        {
            var known = _accounts.Select(a => (a.IsOffline, a.Uuid.Replace("-", "").ToLowerInvariant())).ToHashSet();
            var additions = new List<StoredAccount>();
            foreach (var profile in profiles)
            {
                string normalizedUuid = profile.Uuid.Replace("-", "").ToLowerInvariant();
                if (!known.Add((profile.Offline, normalizedUuid))) continue;
                additions.Add(new StoredAccount
                {
                    Name = profile.Name,
                    Uuid = normalizedUuid,
                    Source = profile.Offline ? OfflineAccount.SourceName : "microsoft",
                    AccessToken = profile.Offline ? OfflineAccount.OfflineToken : ""
                });
            }
            if (additions.Count == 0) return 0;
            WriteLocked(_accounts.Concat(additions).ToList());
            _accounts.AddRange(additions);
            return additions.Count;
        }
    }

    public bool Remove(string id) => RemoveMany(new[] { id }) > 0;

    public int RemoveMany(IEnumerable<string> ids)
    {
        lock (_sync)
        {
            var selected = ids.ToHashSet(StringComparer.Ordinal);
            var remaining = _accounts.Where(a => !selected.Contains(a.Id)).ToList();
            if (remaining.Count == _accounts.Count) return 0;
            WriteLocked(remaining);
            return _accounts.RemoveAll(a => selected.Contains(a.Id));
        }
    }
}
