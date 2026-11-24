using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia;
using Microsoft.Extensions.DependencyInjection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PostIt.Services;
using Yavsc.Abstract.Identity;
using Yavsc.Abstract.Resources;
using Yavsc.Api.Client;
using Yavsc.Abstract.Administration;

namespace PostIt.ViewModels;

public partial class AdministrationPageViewModel : ViewModelBase
{
    private readonly YavscApiClient? _api;
    private readonly ResourceUsageApiClient? _usageClient;
    private readonly SessionStatusViewModel? _session;
    private readonly AdministrationApiClient? _administrationClient;
    private AdministrationApiClient? UserSearchClient =>
        _administrationClient ?? (_api is null
            ? null
            : new AdministrationApiClient(_api, () => _api.Settings.ApiUrl));

    public ObservableCollection<ResourceUsageSummary> UsageOverview { get; } = new();

    public ResourceUsageSummary? SelectedUsage =>
        UsageOverview.FirstOrDefault(usage => usage.UserId == SelectedUser?.UserId);

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial ObservableCollection<UserInfo> Users { get; set; } = new();

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int UserPage { get; set; } = 1;

    [ObservableProperty]
    public partial bool HasNextUserPage { get; set; }

    public bool HasPreviousUserPage => UserPage > 1;

    [ObservableProperty]
    public partial UserInfo? SelectedUser { get; set; }

    public override bool CanNavigateNext { get => false; protected set { _ = value; } }
    public override bool CanNavigatePrevious { get => true; protected set { _ = value; } }

    public AdministrationPageViewModel(YavscApiClient? api,
        ResourceUsageApiClient? usageClient = null, SessionStatusViewModel? session = null,
        AdministrationApiClient? administrationClient = null)
    {
        _api = api;
        _usageClient = usageClient;
        _session = session;
        _administrationClient = administrationClient;
        NewClient();
        NewScope();
        NewMailingTemplate();
    }

    public AdministrationPageViewModel() : this(null) { }

    public Task InitializeAsync() => RefreshAsync();

    [RelayCommand]
    private async Task OpenResourceUsageReliefAsync()
    {
        ResourceUsageReliefPageViewModel? page = null;
        try
        {
            if (_session?.IsAdministrator != true)
                throw new UnauthorizedAccessException("Le rôle Administrator est requis.");
            if (IsBusy) throw new InvalidOperationException("Une opération d’administration est déjà en cours.");
            var app = Application.Current as App ?? throw new InvalidOperationException("Application PostIt indisponible.");
            page = app.ServiceProvider?.GetRequiredService<ResourceUsageReliefPageViewModel>()
                ?? throw new InvalidOperationException("Page de remise de consommation indisponible.");
            page.UsageUpdated += updated =>
            {
                if (_session?.IsAdministrator != true) return;
                var previous = UsageOverview.FirstOrDefault(u => u.UserId == updated.UserId);
                if (previous is null) UsageOverview.Add(updated);
                else UsageOverview[UsageOverview.IndexOf(previous)] = updated;
                OnPropertyChanged(nameof(SelectedUsage));
            };
            await page.InitializeAsync(SelectedUser?.UserId);
            if (_session?.IsAdministrator != true)
                throw new UnauthorizedAccessException("Le rôle Administrator est requis.");
            await app.PushPageAsync(page);
        }
        catch (Exception error)
        {
            page?.Dispose();
            NotificationService.Instance.PostError($"Remise de consommation indisponible : {error.Message}");
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        UserPage = 1;
        HasNextUserPage = false;
    }

    partial void OnUserPageChanged(int value)
    {
        OnPropertyChanged(nameof(HasPreviousUserPage));
        PreviousUserPageCommand.NotifyCanExecuteChanged();
        NextUserPageCommand.NotifyCanExecuteChanged();
    }

    partial void OnHasNextUserPageChanged(bool value)
        => NextUserPageCommand.NotifyCanExecuteChanged();

    partial void OnIsBusyChanged(bool value)
    {
        SearchUsersCommand.NotifyCanExecuteChanged();
        PreviousUserPageCommand.NotifyCanExecuteChanged();
        NextUserPageCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedUserChanged(UserInfo? value) => OnPropertyChanged(nameof(SelectedUsage));

    [RelayCommand]
    public async Task RefreshAsync()
    {
        ClearAdministrationData();
        if (_session?.IsAdministrator != true)
        {
            NotificationService.Instance.PostWarning("Le rôle Administrator est requis.");
            return;
        }
        if (_api is null || _usageClient is null || UserSearchClient is null)
        {
            NotificationService.Instance.PostError("Client API d’administration indisponible.");
            return;
        }

        IsBusy = true;
        try
        {
            var usage = await _usageClient.GetAdminOverviewAsync().ConfigureAwait(true)
                ?? throw new InvalidOperationException("Le serveur a renvoyé une liste d’usages vide.");
            if (!_session.IsAdministrator)
            {
                ClearAdministrationData();
                NotificationService.Instance.PostWarning("Le rôle Administrator est requis.");
                return;
            }
            foreach (var item in usage)
                UsageOverview.Add(item);

            await LoadUsersPageCoreAsync(1);
            OnPropertyChanged(nameof(SelectedUsage));
            if (_administrationClient is not null)
                await LoadToolsAsync();
            if (Users.Count > 0)
                NotificationService.Instance.PostInfo($"{Users.Count} utilisateur(s) affiché(s), page {UserPage}.");
            else
                NotificationService.Instance.PostInfo("Aucun utilisateur trouvé.");
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
        {
            if (!_session.IsAdministrator)
            {
                ClearAdministrationData();
                NotificationService.Instance.PostWarning("Le rôle Administrator est requis.");
            }
            else
                NotificationService.Instance.PostWarning($"Quota insuffisant : les usages restent consultables. {ex.Message}");
        }
        catch (Exception ex)
        {
            ClearAdministrationData();
            NotificationService.Instance.PostError($"Accès administration refusé ou indisponible : {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task SearchUsersAsync() => LoadUsersPageAsync(1);

    [RelayCommand(CanExecute = nameof(CanGoToPreviousUserPage))]
    private Task PreviousUserPageAsync() => LoadUsersPageAsync(UserPage - 1);

    [RelayCommand(CanExecute = nameof(CanGoToNextUserPage))]
    private Task NextUserPageAsync() => LoadUsersPageAsync(UserPage + 1);

    private bool CanGoToPreviousUserPage() => !IsBusy && UserPage > 1;
    private bool CanGoToNextUserPage() => !IsBusy && HasNextUserPage;

    private async Task LoadUsersPageAsync(int page)
    {
        if (IsBusy)
            return;
        if (_session?.IsAdministrator != true)
        {
            Users.Clear();
            SelectedUser = null;
            HasNextUserPage = false;
            NotificationService.Instance.PostWarning("Le rôle Administrator est requis.");
            return;
        }
        if (UserSearchClient is null)
        {
            NotificationService.Instance.PostError("Client API d’administration indisponible.");
            return;
        }

        IsBusy = true;
        try
        {
            await LoadUsersPageCoreAsync(page);
            if (Users.Count > 0)
                NotificationService.Instance.PostInfo($"{Users.Count} utilisateur(s) affiché(s), page {UserPage}.");
            else
                NotificationService.Instance.PostInfo("Aucun utilisateur trouvé.");
        }
        catch (Exception ex)
        {
            Users.Clear();
            SelectedUser = null;
            HasNextUserPage = false;
            NotificationService.Instance.PostError($"Recherche d’utilisateurs indisponible : {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadUsersPageCoreAsync(int page)
    {
        var client = UserSearchClient;
        if (client is null)
            throw new InvalidOperationException("Client API d’administration indisponible.");

        var result = await client.SearchUsersAsync(
            SearchText.Trim(), page).ConfigureAwait(true);
        if (_session?.IsAdministrator != true)
        {
            Users.Clear();
            SelectedUser = null;
            HasNextUserPage = false;
            NotificationService.Instance.PostWarning("Le rôle Administrator est requis.");
            return;
        }

        Users.Clear();
        foreach (var user in result.Users)
            Users.Add(user);
        SelectedUser = null;
        UserPage = page;
        HasNextUserPage = result.HasNextPage;
        OnPropertyChanged(nameof(SelectedUsage));
    }

    private void ClearAdministrationData()
    {
        PaymentPurgeReport = "";
        Users.Clear();
        UsageOverview.Clear();
        SelectedUser = null;
        Summary = null;
        Roles.Clear();
        RoleMembers.Clear();
        Clients.Clear();
        Scopes.Clear();
        MailingTemplates.Clear();
        MailingCriteria.Clear();
        SelectedRole = null;
        SelectedMember = null;
        NewClient();
        NewScope();
        NewMailingTemplate();
        NewSecretValue = null;
        SecretInput = "";
        SecretDescription = "";
        SecretExpiration = "";
        EntryKey = "";
        EntryValue = "";
        EnrollUserId = "";
        ConfirmDestructiveAction = false;
        UserPage = 1;
        HasNextUserPage = false;
        OnPropertyChanged(nameof(SelectedUsage));
    }
}
