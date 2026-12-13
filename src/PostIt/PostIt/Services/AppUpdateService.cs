using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using PostIt.ViewModels;
using Yavsc.Abstract.Updates;
using Yavsc.Api.Client;

namespace PostIt.Services;

public sealed partial class AppUpdateService : ObservableObject
{
    private readonly AppUpdatesApiClient _api;
    private readonly Settings _settings;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public AppUpdateService(IYavscApiClient api, Settings settings)
    {
        _api = new AppUpdatesApiClient(api, () => settings.ApiUrl);
        _settings = settings;
        settings.Saved += (_, _) => _ = CheckAsync();
    }

    [ObservableProperty]
    public partial bool IsChecking { get; private set; }

    [ObservableProperty]
    public partial bool IsInstalling { get; private set; }

    [ObservableProperty]
    public partial AppUpdateResponse? Update { get; private set; }

    [ObservableProperty]
    public partial string? Status { get; private set; }

    public bool IsAvailable => Update?.Available == true;
    public string? AvailableVersion => Update?.Version;
    public bool CanInstall => IsAvailable && !IsInstalling
        && Platform.InstallAppUpdateAsync is not null;

    public async Task CheckAsync(CancellationToken ct = default)
    {
        if (!OperatingSystem.IsAndroid() || !await _gate.WaitAsync(0, ct).ConfigureAwait(false))
            return;
        try
        {
            IsChecking = true;
            Status = "Recherche d'une mise a jour...";
            Update = null;
            var architecture = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.Arm64 => "arm64",
                Architecture.X64 => "x64",
                _ => throw new PlatformNotSupportedException(
                    "Cette architecture Android ne prend pas en charge les mises a jour PostIt.")
            };
            Update = await _api.GetAndroidAsync(
                ReadCurrentVersion(), architecture, _settings.AllowInsiderUpdates, ct)
                .ConfigureAwait(true);
            Status = Update.Available
                ? $"PostIt {Update.Version} est disponible."
                : "PostIt est a jour.";
        }
        catch (Exception ex)
        {
            Status = $"Impossible de verifier les mises a jour : {ex.Message}";
            Console.Error.WriteLine($"PostIt update check failed: {ex}");
        }
        finally
        {
            IsChecking = false;
            _gate.Release();
        }
    }

    public async Task InstallAsync(CancellationToken ct = default)
    {
        if (Update is not { Available: true, DownloadUrl: not null, Version: not null } update)
            return;
        if (Platform.InstallAppUpdateAsync is not { } install)
        {
            Status = "L'installation automatique n'est pas prise en charge sur cette plateforme.";
            return;
        }

        try
        {
            IsInstalling = true;
            Status = $"Telechargement de PostIt {update.Version}...";
            await install(update.DownloadUrl, update.Version, ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            Status = "Mise a jour annulee.";
        }
        catch (Exception ex)
        {
            Status = $"Echec de la mise a jour : {ex.Message}";
            NotificationService.Instance.PostError(Status);
            Console.Error.WriteLine($"PostIt update installation failed: {ex}");
        }
        finally
        {
            IsInstalling = false;
        }
    }

    partial void OnUpdateChanged(AppUpdateResponse? value)
    {
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(AvailableVersion));
        OnPropertyChanged(nameof(CanInstall));
    }

    partial void OnIsInstallingChanged(bool value)
        => OnPropertyChanged(nameof(CanInstall));

    private static string ReadCurrentVersion()
    {
        var value = typeof(App).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(value)
            && ApplicationSemanticVersion.TryParse(value, out _))
            return value;
        return typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
