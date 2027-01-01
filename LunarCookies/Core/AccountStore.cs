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
    public bool NeedsSignIn => !IsOffline && !HasRefresh && string.IsNullOrWhiteSpace(AccessToken);

    [JsonIgnore]
    public string SourceLabel => IsOffline ? "Cracked" : NeedsSignIn ? "Profile only" : Source switch
    {
        "microsoft" => "Microsoft",
        "token" => "Token",
        "localts" => "Localts",
        "cookie" => "Cookie",
        _ => HasRefresh ? "Localts" : "Online"
    };

    [JsonIgnore]
    public string DisplayLabel => $"{Name} ({SourceLabel}) · {Uuid[..Math.Min(Uuid.Length, 8)]}";

    public bool Matches(string query)
    {
        string term = query.Trim();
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

    public IReadOnlyList<StoredAccount> Accounts => _accounts;

    public void Load()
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

    public void Save()
    {
        Write(_accounts);
    }

    public StoredAccount Upsert(MinecraftProfile profile, string source)
    {
        bool offline = string.Equals(source, OfflineAccount.SourceName, StringComparison.OrdinalIgnoreCase);
        int index = _accounts.FindIndex(a => a.IsOffline == offline && SameUuid(a.Uuid, profile.Uuid));
        var existing = index < 0 ? null : _accounts[index];

        // Preserve the login method only for reimports of the same identity.
        bool preserve = existing?.HasRefresh == true && source != "microsoft"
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
        Write(next);
        if (existing == null) _accounts.Add(updated);
        else _accounts[index] = updated;
        return updated;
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
        account.Name = profile.Name;
        account.Uuid = profile.Uuid;
        account.AccessToken = profile.Token;
        if (!string.IsNullOrWhiteSpace(profile.RefreshToken))
            account.RefreshToken = profile.RefreshToken;
        account.LastUsedAt = DateTimeOffset.UtcNow;
        Save();
    }

    private void Write(List<StoredAccount> accounts)
    {
        if (_loadFailed)
            throw new IOException("Unable to load saved accounts. Restore the account file before making changes.");
        string temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(accounts, JsonOptions));
            File.Move(temp, _path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    // Profile-list imports never replace an existing login or modify another profile.
    internal int AddProfiles(IEnumerable<ProfileIdentity> profiles)
    {
        var known = _accounts.Select(a => (a.IsOffline, a.Uuid.Replace("-", "").ToLowerInvariant())).ToHashSet();
        var additions = new List<StoredAccount>();
        foreach (var profile in profiles)
        {
            if (!known.Add((profile.Offline, profile.Uuid))) continue;
            additions.Add(new StoredAccount
            {
                Name = profile.Name,
                Uuid = profile.Uuid,
                Source = profile.Offline ? OfflineAccount.SourceName : "microsoft",
                AccessToken = profile.Offline ? OfflineAccount.OfflineToken : ""
            });
        }
        if (additions.Count == 0) return 0;
        Write(_accounts.Concat(additions).ToList());
        _accounts.AddRange(additions);
        return additions.Count;
    }

    public bool Remove(string id) => RemoveMany(new[] { id }) > 0;

    public int RemoveMany(IEnumerable<string> ids)
    {
        var selected = ids.ToHashSet(StringComparer.Ordinal);
        var remaining = _accounts.Where(a => !selected.Contains(a.Id)).ToList();
        if (remaining.Count == _accounts.Count) return 0;
        Write(remaining);
        return _accounts.RemoveAll(a => selected.Contains(a.Id));
    }
}
