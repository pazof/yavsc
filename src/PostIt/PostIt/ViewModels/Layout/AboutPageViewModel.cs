using System;
using System.ComponentModel;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PostIt.Services;

namespace PostIt.ViewModels;

/// <summary>
/// ViewModel de la page « À propos de PostIt ». Page statique :
/// version de l'application, description, licence et liens vers le
/// dépôt Forgejo et son suivi de tickets.
/// </summary>
public partial class AboutPageViewModel : ViewModelBase
{
    public const string RepositoryUrl = "https://forgejo.pschneider.fr/notazof/yavsc";
    public const string IssuesUrl = RepositoryUrl + "/issues";

    private readonly Settings? _settings;
    private readonly AppUpdateService? _updates;

    public AboutPageViewModel(Settings? settings = null, AppUpdateService? updates = null)
    {
        _settings = settings;
        _updates = updates;
        if (_updates is not null)
            _updates.PropertyChanged += OnUpdateChanged;
        Version = ReadVersion();
    }

    public string Version { get; }
    public bool IsUpdateAvailable => _updates?.IsAvailable == true;
    public bool CanInstallUpdate => _updates?.CanInstall == true;
    public string? AvailableUpdateVersion => _updates?.AvailableVersion;
    public string UpdateStatus => _updates?.Status ?? string.Empty;

    public Uri TermsUri => new(new Uri(
        (_settings?.Authentication.Authority ?? AuthenticationSettings.DefaultAuthority).TrimEnd('/') + "/"), "Home/CGU");
    public Uri SubscriptionsUri => new(new Uri(
        (_settings?.Authentication.Authority ?? AuthenticationSettings.DefaultAuthority).TrimEnd('/') + "/"), "ResourceSubscription");


    public string Description { get; } =
        "PostIt est le client de la plateforme Yavsc : blog, devis, " +
        "demandes de prestations et fichiers personnels.";

    public string License { get; } =
        "Licence WTFPL — Do What The Fuck You Want To Public License, version 2";

    public override bool CanNavigateNext
    {
        get => false;
        protected set => throw new NotImplementedException();
    }

    public override bool CanNavigatePrevious
    {
        get => true;
        protected set => throw new NotImplementedException();
    }

    [RelayCommand]
    private Task OpenRepository() => OpenUrlAsync(RepositoryUrl);

    [RelayCommand]
    private Task OpenIssues() => OpenUrlAsync(IssuesUrl);

    [RelayCommand]
    private Task OpenTerms() => OpenUrlAsync(TermsUri.AbsoluteUri);

    [RelayCommand]
    private Task OpenSubscriptions() => SubscriptionsPageViewModel.OpenAsync();

    [RelayCommand(CanExecute = nameof(CanInstallUpdate))]
    private Task InstallUpdate()
        => _updates?.InstallAsync() ?? Task.CompletedTask;

    private void OnUpdateChanged(object? sender, PropertyChangedEventArgs args)
    {
        OnPropertyChanged(nameof(IsUpdateAvailable));
        OnPropertyChanged(nameof(CanInstallUpdate));
        OnPropertyChanged(nameof(AvailableUpdateVersion));
        OnPropertyChanged(nameof(UpdateStatus));
        InstallUpdateCommand.NotifyCanExecuteChanged();
    }

    private async Task OpenUrlAsync(string url)
    {
        var app = (App)App.Current!;
        var topLevel = TopLevel.GetTopLevel(app.View);
        if (topLevel is null || !await topLevel.Launcher.LaunchUriAsync(new Uri(url)).ConfigureAwait(true))
        {
            NotificationService.Instance.PostError("Impossible d'ouvrir le navigateur : " + url);
        }
    }

    private static string ReadVersion()
    {
        var assembly = typeof(AboutPageViewModel).Assembly;
        var info = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (!string.IsNullOrEmpty(info))
        {
            // "1.1.0-estimate.1+364.Branch.x.Sha.y" → "1.1.0-estimate.1"
            var plus = info.IndexOf('+');
            return plus > 0 ? info[..plus] : info;
        }

        return assembly.GetName().Version?.ToString() ?? "inconnue";
    }
}
