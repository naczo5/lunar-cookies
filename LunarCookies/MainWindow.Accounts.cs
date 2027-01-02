using System.IO;
using LunarCookies.Core;
using LunarCookies.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace LunarCookies;

public sealed partial class MainWindow
{
    private bool _syncingAccounts;

    private void ReloadAccounts(string? selectId = null)
    {
        string? selected = selectId ?? ViewModel.SelectedAccount?.Id;
        _syncingAccounts = true;
        try
        {
            ViewModel.ReplaceAccounts(_store.Accounts, _currentSessionUuid);
            if (selectId != null) AccountSearch.Text = "";
        }
        finally { _syncingAccounts = false; }
        FilterAccounts(selected);
    }

    private void FilterAccounts(string? selectId = null)
    {
        _syncingAccounts = true;
        try
        {
            var visible = ViewModel.Accounts.Where(c => c.Account.Matches(AccountSearch.Text)).ToList();
            AccountGrid.ItemsSource = visible;
            AccountGrid.SelectedItems.Clear();
            if (visible.FirstOrDefault(c => c.Id == selectId) is { } selected)
                AccountGrid.SelectedItem = selected;
            SyncAccountSelection();
            EmptyAccountsTitle.Text = ViewModel.HasAccounts ? "No matching accounts" : "No accounts yet";
            EmptyAccountsHint.Text = ViewModel.HasAccounts ? "Try a different search."
                : MicrosoftSignIn.IsAvailable ? "Sign in, import a profile list or add an offline account."
                : "Import a profile list or add an offline account.";
            EmptyAccountsState.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            AccountGrid.Visibility = visible.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            ResizeAccountCards(AccountGrid.ActualWidth);
        }
        finally { _syncingAccounts = false; }
    }

    private void AccountSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_syncingAccounts && _settingsReady) FilterAccounts(ViewModel.SelectedAccount?.Id);
    }

    private void SyncAccountSelection()
    {
        ViewModel.SetAccountSelection(AccountGrid.SelectedItems.Cast<AccountCardViewModel>());
        if (!ReferenceEquals(SettingsAccountComboBox.SelectedItem, ViewModel.SelectedAccount))
            SettingsAccountComboBox.SelectedItem = ViewModel.SelectedAccount;
    }

    private void AccountGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingAccounts) return;
        _syncingAccounts = true;
        try { SyncAccountSelection(); }
        finally { _syncingAccounts = false; }
    }

    private void SettingsAccount_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncingAccounts && SettingsAccountComboBox.SelectedItem is AccountCardViewModel card
            && ViewModel.SelectedAccount != card)
        {
            _syncingAccounts = true;
            try { AccountSearch.Text = ""; }
            finally { _syncingAccounts = false; }
            FilterAccounts(card.Id);
        }
    }

    private void SelectAllAccounts_Click(object sender, RoutedEventArgs e) => AccountGrid.SelectAll();
    private void ClearAccountSelection_Click(object sender, RoutedEventArgs e) => AccountGrid.SelectedItems.Clear();

    private async void CheckNameEligibility_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedAccount?.Account is not { } account || !ViewModel.CanManageProfile) return;
        await RunBusyAsync(async () =>
        {
            ViewModel.NicknameStatus = "Checking eligibility…";
            try
            {
                bool allowed = await ProfileManager.CanChangeNameAsync(account, _store, _lifetime.Token);
                ViewModel.NicknameStatus = allowed
                    ? "This account can change its name now."
                    : "Minecraft does not currently allow a name change for this account.";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ViewModel.NicknameStatus = "Unable to check eligibility. Check your connection and sign-in.";
            }
        });
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var selected = ViewModel.Accounts.Where(c => c.IsSelected).ToArray();
        if (ViewModel.IsBusy || selected.Length == 0) return;
        var dialog = new ContentDialog
        {
            XamlRoot = RootLayout.XamlRoot,
            Title = selected.Length == 1 ? $"Delete {selected[0].Name}?" : $"Delete {selected.Length} accounts?",
            Content = "This removes the selected saved profiles and credentials. The active game session stays unchanged.\n\n"
                + string.Join("\n", selected.Take(6).Select(c => c.Account.DisplayLabel))
                + (selected.Length > 6 ? $"\n… and {selected.Length - 6} more" : ""),
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await TryShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
        await RunBusyAsync(() =>
        {
            try
            {
                int removed = _store.RemoveMany(selected.Select(c => c.Id));
                ReloadAccounts();
                ShowNotice("Saved accounts", $"Removed {removed} of {selected.Length} selected.", InfoBarSeverity.Success);
            }
            catch (IOException ex)
            {
                ShowNotice("Unable to save accounts", ex.Message, InfoBarSeverity.Error);
            }
            return Task.CompletedTask;
        });
    }

    private async void MicrosoftSignIn_Click(object sender, RoutedEventArgs e) =>
        await SignInWithMicrosoftAsync(null);

    private async Task SignInWithMicrosoftAsync(StoredAccount? expected)
    {
        if (ViewModel.IsBusy || !MicrosoftSignIn.IsAvailable) return;
        string warning = expected?.HasRefresh == true
            ? "\n\nNote: signing in with Microsoft will replace this account's saved refresh token with a ~24h session token."
            : "";
        var dialog = new ContentDialog
        {
            XamlRoot = RootLayout.XamlRoot,
            Title = expected == null ? "Sign in with Microsoft" : $"Sign in as {expected.Name}",
            Content = "Choose your account in the browser. The Minecraft session will be saved in plaintext on this Windows account." + warning,
            PrimaryButtonText = "Open browser",
            CloseButtonText = "Cancel"
        };
        if (await TryShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
        await RunBusyAsync(async () =>
        {
            ShowNotice("Microsoft sign-in", "Complete sign-in in your browser. This request expires in three minutes.", InfoBarSeverity.Informational);
            MinecraftProfile profile;
            try
            {
                profile = await MicrosoftSignIn.SignInAsync(_lifetime.Token);
            }
            catch (Exception ex) when (ex is CookieAuthException or ArgumentException)
            {
                ShowNotice("Sign-in failed", ex.Message, InfoBarSeverity.Error);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ShowNotice("Sign-in failed", "Microsoft or Minecraft could not complete sign-in. Please try again.", InfoBarSeverity.Error);
                return;
            }
            if (expected != null && !SameUuid(expected.Uuid, profile.Uuid))
            {
                ShowNotice("Different account", "The Minecraft UUID did not match the selected profile. Nothing was saved.", InfoBarSeverity.Warning);
                return;
            }
            try
            {
                var saved = _store.Upsert(profile, "microsoft");
                ReloadAccounts(saved.Id);
                ShowNotice("Signed in", $"Saved {profile.Name}. Select Use account to switch in Minecraft.", InfoBarSeverity.Success);
            }
            catch (IOException ex)
            {
                ShowNotice("Unable to save account", ex.Message, InfoBarSeverity.Error);
            }
        });
    }

    private static bool IsProfileList(string name) =>
        name.Equals(ProfileImport.ModFile, StringComparison.OrdinalIgnoreCase)
        || Path.GetExtension(name).ToLowerInvariant() is ".ias" or ".csv";

    private async void ImportProfiles_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy) return;
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var files = await picker.PickMultipleFilesAsync();
            if (files.Count > 0 && !ViewModel.IsBusy)
                await ImportProfilePathsAsync(files.Select(f => f.Path).ToArray());
        }
        catch (Exception ex)
        {
            Log($"Profile file picker failed: {ex.Message}");
            ShowNotice("Unable to pick files", ex.Message, InfoBarSeverity.Warning);
        }
    }

    private async void ImportProfileFolder_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy) return;
        try
        {
            var picker = new FolderPicker();
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var folder = await picker.PickSingleFolderAsync();
            if (folder != null && !ViewModel.IsBusy)
                await ImportProfilePathsAsync(new[] { folder.Path });
        }
        catch (Exception ex)
        {
            Log($"Profile folder picker failed: {ex.Message}");
            ShowNotice("Unable to pick folder", ex.Message, InfoBarSeverity.Warning);
        }
    }

    private async void PasteProfiles_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy) return;
        var text = new TextBox { AcceptsReturn = true, MinHeight = 140, MaxHeight = 300,
            Header = "One offline name per line, CSV with name and UUID, or JSON", PlaceholderText = "One player per line" };
        var dialog = new ContentDialog { XamlRoot = RootLayout.XamlRoot, Title = "Paste profile list",
            Content = text, PrimaryButtonText = "Review", CloseButtonText = "Cancel" };
        if (await TryShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
        await RunBusyAsync(async () =>
        {
            List<ProfileIdentity> entries;
            try { entries = ProfileImport.ReadText(text.Text); }
            catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException or InvalidOperationException)
            {
                ShowNotice("Invalid profile list", "Use offline names, name,uuid rows or a JSON array/object of profiles.", InfoBarSeverity.Error);
                return;
            }
            await ReviewProfilesAsync(entries, 0);
        });
    }

    private Task ImportProfilePathsAsync(string[] paths) => RunBusyAsync(async () =>
    {
        (List<ProfileIdentity> Profiles, int Rejected) batch;
        try
        {
            batch = await Task.Run(() => ProfileImport.ReadBatch(paths, _lifetime.Token), _lifetime.Token);
        }
        catch (InvalidDataException ex)
        {
            ShowNotice("Profile import failed", ex.Message, InfoBarSeverity.Error);
            return;
        }
        await ReviewProfilesAsync(batch.Profiles, batch.Rejected);
    });

    private async Task ReviewProfilesAsync(List<ProfileIdentity> profiles, int rejected)
    {
        if (profiles.Count == 0)
        {
            ShowNotice("No profiles found", $"Choose profile lists or a modern CookieIAS account file. Skipped files: {rejected}.", InfoBarSeverity.Warning);
            return;
        }
        int offline = profiles.Count(p => p.Offline);
        var dialog = new ContentDialog
        {
            XamlRoot = RootLayout.XamlRoot,
            Title = $"Import {profiles.Count} profiles?",
            Content = $"{offline} offline, {profiles.Count - offline} Microsoft. Skipped files: {rejected}.\n\n"
                + "Only names and UUIDs are imported. Existing accounts are kept. "
                + (profiles.Count == offline ? "" : MicrosoftSignIn.IsAvailable
                    ? "New Microsoft profiles require browser sign-in."
                    : "New Microsoft profiles are view-only because this build has no browser sign-in.")
                + "\n\n"
                + string.Join(", ", profiles.Take(10).Select(p => p.Name)) + (profiles.Count > 10 ? "…" : ""),
            PrimaryButtonText = "Import",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await TryShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
        try
        {
            int added = _store.AddProfiles(profiles);
            _syncingAccounts = true;
            try { AccountSearch.Text = ""; }
            finally { _syncingAccounts = false; }
            ReloadAccounts();
            ShowNotice("Profile import", $"Added {added}. Already present: {profiles.Count - added}. Skipped files: {rejected}.",
                rejected == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        }
        catch (IOException ex)
        {
            ShowNotice("Unable to save profiles", ex.Message, InfoBarSeverity.Error);
        }
    }
}
