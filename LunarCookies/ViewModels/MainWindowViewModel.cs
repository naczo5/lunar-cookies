using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LunarCookies.Core;
using Microsoft.UI.Xaml;

namespace LunarCookies.ViewModels;

public sealed class AccountCardViewModel : INotifyPropertyChanged
{
    private bool _isCurrent;
    private bool _isSelected;

    public AccountCardViewModel(StoredAccount account)
    {
        Account = account;
    }

    public StoredAccount Account { get; }
    public string Id => Account.Id;
    public string Name => Account.Name;
    public string Initials
    {
        get
        {
            string[] parts = Account.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                return "?";
            if (parts.Length == 1)
                return parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant();
            return string.Concat(parts.Take(2).Select(p => char.ToUpperInvariant(p[0])));
        }
    }

    public string SourceLabel => Account.SourceLabel;
    public string LastUsedLabel => Account.LastUsedAt is { } used
        ? $"Used {FormatRelative(used)}"
        : $"Added {FormatRelative(Account.AddedAt)}";
    public string UuidLabel => string.IsNullOrWhiteSpace(Account.Uuid) ? "UUID unavailable" : Account.Uuid;

    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            if (_isCurrent == value)
                return;
            _isCurrent = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCurrent)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentVisibility)));
        }
    }
    public Visibility CurrentVisibility => IsCurrent ? Visibility.Visible : Visibility.Collapsed;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
                return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectionVisibility)));
        }
    }
    public Visibility SelectionVisibility => IsSelected ? Visibility.Visible : Visibility.Collapsed;

    public event PropertyChangedEventHandler? PropertyChanged;

    private static string FormatRelative(DateTimeOffset value)
    {
        TimeSpan age = DateTimeOffset.UtcNow - value;
        if (age.TotalMinutes < 1) return "just now";
        if (age.TotalHours < 1) return $"{Math.Max(1, (int)age.TotalMinutes)}m ago";
        if (age.TotalDays < 1) return $"{Math.Max(1, (int)age.TotalHours)}h ago";
        if (age.TotalDays < 7) return $"{Math.Max(1, (int)age.TotalDays)}d ago";
        return value.ToLocalTime().ToString("yyyy-MM-dd");
    }

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public sealed class MainWindowViewModel : INotifyPropertyChanged
{
    private AccountCardViewModel? _selectedAccount;
    private ServerCardViewModel? _selectedServer;
    private bool _isBusy;
    private bool _isConnected;
    private string _connectionStatus = "Not connected";
    private string _sessionStatus = "No active bridge session";
    private string _currentUsername = "—";
    private string _currentUuid = "—";
    private string _worldStatus = "Unknown";
    private string _processStatus = "Minecraft not detected";
    private string _logText = "";
    private string _directConnectAddress = "";
    private bool _minimizeToTray = true;
    private bool _exitWhenMinecraftCloses = true;
    private bool _populateLunarAccountManager;
    private bool _isCosmeticsUnlocked;
    private string _cosmeticsStatus = "Ready to patch";
    private string _cosmeticsDetails = "Unlock every cloak, wing, emote, badge, and spray on Lunar Client.";
    private bool _autoUnlockCosmetics;
    private bool _showCosmeticsTab;

    private string _skinPath = "";
    private string _skinStatus = "";
    private bool _isSlimSkin;
    private string _newNickname = "";
    private string _nicknameStatus = "";

    public ObservableCollection<AccountCardViewModel> Accounts { get; } = new();
    public ObservableCollection<ServerCardViewModel> Servers { get; } = new();

    public AccountCardViewModel? SelectedAccount => _selectedAccount;
    public int SelectionCount { get; private set; }
    public string SelectionSummary => SelectionCount == 0 ? "Ctrl / Shift to select" : $"{SelectionCount} selected";
    public string DeleteAccountLabel => SelectionCount > 1 ? $"Delete ({SelectionCount})" : "Delete";
    public Visibility MicrosoftSignInVisibility => MicrosoftSignIn.IsAvailable ? Visibility.Visible : Visibility.Collapsed;
    public string UseAccountLabel => MicrosoftSignIn.IsAvailable && SelectedAccount?.Account.NeedsSignIn == true
        ? "Sign in" : "Use account";

    public void SetAccountSelection(IEnumerable<AccountCardViewModel> selected)
    {
        var cards = selected.ToHashSet();
        foreach (var card in Accounts) card.IsSelected = cards.Contains(card);
        SelectionCount = cards.Count;
        string? previousId = _selectedAccount?.Id;
        var single = cards.Count == 1 ? cards.Single() : null;
        if (SetField(ref _selectedAccount, single, nameof(SelectedAccount)))
        {
            NewNickname = single?.Name ?? "";
            if (!string.Equals(previousId, single?.Id, StringComparison.Ordinal))
            {
                NicknameStatus = "";
                SkinStatus = "";
            }
            OnPropertyChanged(nameof(SelectedAccountNote));
        }
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(DeleteAccountLabel));
        OnPropertyChanged(nameof(UseAccountLabel));
        RaiseCommandState();
    }

    public ServerCardViewModel? SelectedServer
    {
        get => _selectedServer;
        set
        {
            if (SetField(ref _selectedServer, value))
            {
                foreach (ServerCardViewModel server in Servers)
                    server.IsSelected = ReferenceEquals(server, value);
                RaiseCommandState();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetField(ref _isBusy, value))
                RaiseCommandState();
        }
    }

    public bool IsConnected
    {
        get => _isConnected;
        set
        {
            if (SetField(ref _isConnected, value))
                RaiseCommandState();
        }
    }

    public string ConnectionStatus { get => _connectionStatus; set => SetField(ref _connectionStatus, value); }
    public string SessionStatus { get => _sessionStatus; set => SetField(ref _sessionStatus, value); }
    public string CurrentUsername { get => _currentUsername; set => SetField(ref _currentUsername, value); }
    public string CurrentUuid { get => _currentUuid; set => SetField(ref _currentUuid, value); }
    public string WorldStatus { get => _worldStatus; set => SetField(ref _worldStatus, value); }
    public string ProcessStatus { get => _processStatus; set => SetField(ref _processStatus, value); }
    public string LogText { get => _logText; set => SetField(ref _logText, value); }
    public string DirectConnectAddress
    {
        get => _directConnectAddress;
        set
        {
            if (SetField(ref _directConnectAddress, value))
                RaiseCommandState();
        }
    }
    public bool MinimizeToTray { get => _minimizeToTray; set => SetField(ref _minimizeToTray, value); }
    public bool ExitWhenMinecraftCloses { get => _exitWhenMinecraftCloses; set => SetField(ref _exitWhenMinecraftCloses, value); }
    public bool PopulateLunarAccountManager
    {
        get => _populateLunarAccountManager;
        set => SetField(ref _populateLunarAccountManager, value);
    }
    public bool IsCosmeticsUnlocked
    {
        get => _isCosmeticsUnlocked;
        set
        {
            if (SetField(ref _isCosmeticsUnlocked, value))
            {
                OnPropertyChanged(nameof(CosmeticsBadgeText));
            }
        }
    }
    public string CosmeticsStatus { get => _cosmeticsStatus; set => SetField(ref _cosmeticsStatus, value); }
    public string CosmeticsDetails { get => _cosmeticsDetails; set => SetField(ref _cosmeticsDetails, value); }
    public bool AutoUnlockCosmetics { get => _autoUnlockCosmetics; set => SetField(ref _autoUnlockCosmetics, value); }
    public bool ShowCosmeticsTab
    {
        get => _showCosmeticsTab;
        set
        {
            if (SetField(ref _showCosmeticsTab, value))
                OnPropertyChanged(nameof(CosmeticsTabVisibility));
        }
    }
    public Visibility CosmeticsTabVisibility => ShowCosmeticsTab ? Visibility.Visible : Visibility.Collapsed;
    public string CosmeticsBadgeText => IsCosmeticsUnlocked ? "Unlocked & Active" : "Ready";

    public string SkinPath
    {
        get => _skinPath;
        set
        {
            if (SetField(ref _skinPath, value))
                RaiseCommandState();
        }
    }

    public string SkinStatus
    {
        get => _skinStatus;
        set
        {
            if (SetField(ref _skinStatus, value))
                OnPropertyChanged(nameof(SkinStatusVisibility));
        }
    }
    public Visibility SkinStatusVisibility => string.IsNullOrWhiteSpace(SkinStatus) ? Visibility.Collapsed : Visibility.Visible;

    public bool IsSlimSkin
    {
        get => _isSlimSkin;
        set
        {
            if (SetField(ref _isSlimSkin, value))
                OnPropertyChanged(nameof(SkinModelDescription));
        }
    }
    public string SkinModelDescription => IsSlimSkin ? "Slim (Alex 3px arms)" : "Classic (Steve 4px arms)";

    public string NewNickname
    {
        get => _newNickname;
        set
        {
            if (SetField(ref _newNickname, value))
                RaiseCommandState();
        }
    }

    public string NicknameStatus
    {
        get => _nicknameStatus;
        set
        {
            if (SetField(ref _nicknameStatus, value))
                OnPropertyChanged(nameof(NicknameStatusVisibility));
        }
    }
    public Visibility NicknameStatusVisibility => string.IsNullOrWhiteSpace(NicknameStatus) ? Visibility.Collapsed : Visibility.Visible;

    public string SelectedAccountNote
    {
        get
        {
            if (SelectedAccount == null)
                return "No account selected. Please choose an account to manage.";
            if (SelectedAccount.Account.IsSessionExpired)
                return MicrosoftSignIn.IsAvailable
                    ? "Microsoft session expired. Select this account on Accounts and click Sign in to renew it."
                    : "Microsoft session expired. Browser sign-in is unavailable in this build.";
            if (SelectedAccount.Account.NeedsSignIn)
                return MicrosoftSignIn.IsAvailable
                    ? "Select this profile on Accounts and sign in with Microsoft to manage it."
                    : "This profile has no saved session. Browser sign-in is unavailable in this build.";
            if (SelectedAccount.Account.Source == "microsoft")
                return MicrosoftSignIn.IsAvailable
                    ? "Microsoft account. Sign in again when your Minecraft session expires."
                    : "Microsoft account. Browser sign-in is unavailable in this build.";
            if (SelectedAccount.Account.IsOffline)
                return "Cracked (offline) account: nicknames can be updated instantly with automatic offline UUID derivation. Mojang skin upload requires an online Microsoft account.";
            if (SelectedAccount.Account.HasRefresh)
                return "Localts account: full access to Mojang API for skin uploads and nickname changes (with automatic session token refresh).";
            return "Cookie / token account: access to Mojang API for skin uploads and nickname changes while the current session token remains active.";
        }
    }

    public bool IsNotBusy => !IsBusy;
    public bool CanUseAccount => !IsBusy && SelectedAccount != null
        && (!SelectedAccount.Account.NeedsSignIn || MicrosoftSignIn.IsAvailable);
    public bool CanDeleteAccount => !IsBusy && SelectionCount > 0;
    public bool CanRestore => !IsBusy && IsConnected;
    public bool CanDisconnect => !IsBusy && IsConnected;
    public bool CanPatchCosmetics => !IsBusy;
    public bool CanJoinDirect => !IsBusy && !string.IsNullOrWhiteSpace(DirectConnectAddress);
    public bool CanJoinSelectedServer => !IsBusy && SelectedServer != null;
    public bool CanDeleteServer => !IsBusy && SelectedServer != null;
    public bool HasServers => Servers.Count > 0;

    public bool CanManageProfile => !IsBusy && SelectedAccount is { Account.NeedsSignIn: false };
    public bool CanApplySkin => CanManageProfile && SelectedAccount != null && !string.IsNullOrWhiteSpace(SkinPath) && !SelectedAccount.Account.IsOffline;
    public bool CanApplyNickname => CanManageProfile && !string.IsNullOrWhiteSpace(NewNickname);

    public event PropertyChangedEventHandler? PropertyChanged;

    public void ReplaceAccounts(IEnumerable<StoredAccount> accounts, string? currentUuid)
    {
        Accounts.Clear();
        foreach (StoredAccount account in accounts
                     .OrderByDescending(a => a.LastUsedAt ?? DateTimeOffset.MinValue)
                     .ThenByDescending(a => a.AddedAt))
        {
            Accounts.Add(new AccountCardViewModel(account)
            {
                IsCurrent = SameUuid(account.Uuid, currentUuid)
            });
        }

        SetAccountSelection(Array.Empty<AccountCardViewModel>());
        OnPropertyChanged(nameof(HasAccounts));
        OnPropertyChanged(nameof(SelectedAccountNote));
    }

    public void ReplaceServers(IEnumerable<SavedServer> servers, string? selectedId)
    {
        Servers.Clear();
        foreach (SavedServer server in servers
                     .OrderByDescending(s => s.LastJoinedAt ?? DateTimeOffset.MinValue)
                     .ThenByDescending(s => s.AddedAt))
        {
            Servers.Add(new ServerCardViewModel(server));
        }

        SelectedServer = Servers.FirstOrDefault(s => s.Id == selectedId);
        OnPropertyChanged(nameof(HasServers));
    }

    public bool HasAccounts => Accounts.Count > 0;

    public void MarkCurrentAccount(string? uuid)
    {
        foreach (AccountCardViewModel account in Accounts)
            account.IsCurrent = SameUuid(account.Account.Uuid, uuid);
    }

    public void AppendLog(string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        LogText = string.IsNullOrEmpty(LogText) ? line : $"{LogText}{Environment.NewLine}{line}";
    }

    public void ClearSession()
    {
        IsConnected = false;
        ConnectionStatus = "Not connected";
        SessionStatus = "No active bridge session";
        CurrentUsername = "—";
        CurrentUuid = "—";
        WorldStatus = "Unknown";
        IsCosmeticsUnlocked = false;
        CosmeticsStatus = "Ready to patch";
        CosmeticsDetails = "Unlock every cloak, wing, emote, badge, and spray on Lunar Client.";
        MarkCurrentAccount(null);
    }

    private static bool SameUuid(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left)
        && !string.IsNullOrWhiteSpace(right)
        && string.Equals(left.Replace("-", ""), right.Replace("-", ""), StringComparison.OrdinalIgnoreCase);

    private void RaiseCommandState()
    {
        OnPropertyChanged(nameof(IsNotBusy));
        OnPropertyChanged(nameof(CanUseAccount));
        OnPropertyChanged(nameof(CanDeleteAccount));
        OnPropertyChanged(nameof(CanRestore));
        OnPropertyChanged(nameof(CanDisconnect));
        OnPropertyChanged(nameof(CanPatchCosmetics));
        OnPropertyChanged(nameof(CanJoinDirect));
        OnPropertyChanged(nameof(CanJoinSelectedServer));
        OnPropertyChanged(nameof(CanDeleteServer));
        OnPropertyChanged(nameof(CanManageProfile));
        OnPropertyChanged(nameof(CanApplySkin));
        OnPropertyChanged(nameof(CanApplyNickname));
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
