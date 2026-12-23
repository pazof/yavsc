using System;
using BruTile.Wms;
using Microsoft.Extensions.DependencyInjection;
using PostIt.Services;
using PostIt.ViewModels;
using PostIt.ViewModels.Blogs;
using PostIt.ViewModels.Capture;
using PostIt.ViewModels.Chat;
using PostIt.Views;
using PostIt.Views.Blogs;
using PostIt.Views.Chat;
using PostIt.Views.Commands;
using PostIt.Views.Video;
using Yavsc.Api.Client;

namespace PostIt.Helpers;

public static class ServiceCollectionHelpers
{
    public static IServiceProvider BuildPostItServices(this ServiceCollection services)
    {
        var settings = new Settings();
        settings.Load();
        if (Platform.AuthenticationRedirectUri is { } redirectUri)
            settings.Authentication.RedirectUri = redirectUri;

        var tokenStore = Platform.CreateTokenStore?.Invoke() ?? new TokenStore(System.IO.Path.Combine(
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData),
            App.AppName, "tokens.json"));

        var api = new YavscApiClient(settings, tokenStore);
        var client = new BlogApiClient(api, settings.BlogsApiUrl);
        var userFilesClient = new UserFilesApiClient(
            api, settings.BlogsApiUrl, () => settings.Authentication.Authority);
        var circleClient = new CircleApiClient(api, settings.BlogsApiUrl);
        var blogAclClient = new BlogAclApiClient(api, settings.BlogsApiUrl);
        var userSearchClient = new UserSearchClient(api, settings.BlogsApiUrl);
        var activityClient = new ActivityApiClient(
            api,
            () => settings.ApiUrl,
            () => settings.Authentication?.Authority);
        var billingClient = new BillingApiClient(api, () => settings.ApiUrl);
        var estimateClient = new EstimateApiClient(api, () => settings.ApiUrl);
        var invoicesClient = new InvoicesApiClient(api, () => settings.ApiUrl);
        var frontClient = new FrontOfficeApiClient(api, () => settings.ApiUrl);
        var resourceUsageClient = new ResourceUsageApiClient(api, () => settings.ApiUrl);
        var administrationClient = new AdministrationApiClient(api, () => settings.ApiUrl);
        var notificationsClient = new NotificationsApiClient(api, () => settings.ApiUrl);
        var podcastClient = new PodcastApiClient(api, () => settings.ApiUrl);
        var userDirectory = new UserDirectory(userSearchClient);
        var reverseGeocoding = new NominatimReverseGeocodingService();

        // Vues
        services.AddTransient<MainWindow>();
        services.AddTransient<MainView>();
        services.AddTransient<BlogsPage>();
        services.AddTransient<VideoPage>();
        services.AddTransient<Editor>();
        services.AddTransient<ReplayEditorPage>();
        services.AddTransient<PodcastsPage>();
        services.AddTransient<PodcastPreparationPage>();
        services.AddTransient<PodcastLivePage>();
        services.AddTransient<PodcastReplaysPage>();


        // Models
        services.AddSingleton<ChatViewModel>();
        services.AddSingleton<ChatHubConnection>();
        services.AddSingleton<MessagingSession>();
        services.AddSingleton(NotificationService.Instance);

        // Android activities need fresh controls; retain state in singleton VMs.
        void AddReusablePage<TPage>() where TPage : class
        {
            if (OperatingSystem.IsAndroid())
                services.AddTransient<TPage>();
            else
                services.AddSingleton<TPage>();
        }

        // On other platforms SettingsPage is a singleton: one and only one
        // instance of the settings UI for the lifetime of the app.
        // This guarantees that (a) the bindings always reflect the
        // current in-memory Settings state, (b) the page already has
        // its DataContext wired up at composition-root time (see
        // below), and (c) PushPageAsync's anti-empilement guard sees
        // the same instance across pushes, so a second Settings tap
        // is a no-op rather than re-pushing the page. Transient would
        // let the user accumulate stale SettingsPage instances on
        // the navigation stack, each bound to a fresh
        // SettingsViewModel and missing any in-flight edits.
        AddReusablePage<SettingsPage>();
        AddReusablePage<AboutPage>();
        AddReusablePage<HomePage>();
        AddReusablePage<SignaturePage>();
        AddReusablePage<CirclesPage>();
        services.AddTransient<ContactsPage>();
        AddReusablePage<ActivitiesPage>();
        services.AddTransient<CommandFormsPage>();
        services.AddTransient<ChatPage>();
        services.AddTransient<CallPage>();
        services.AddTransient<RdvPage>();
        services.AddTransient<AddressEditorPage>();
        services.AddTransient<BrushPage>();
        services.AddTransient<BillingQueriesPage>();
        services.AddTransient<BillingQueryDetailsPage>();
        services.AddTransient<ProviderOngoingRequestsPage>();
        services.AddTransient<EstimateEditionPage>();
        services.AddTransient<EstimateListPage>();
        services.AddTransient<EstimateValidationPage>();
        services.AddTransient<MyFilesPage>();
        services.AddTransient<UserProfilePage>();
        services.AddTransient<SubscriptionsPage>();
        services.AddTransient<PerformerConfigurationPage>();
        services.AddTransient<AdministrationPage>();
        services.AddTransient<ResourceUsageReliefPage>();

        // ViewModels
        services.AddSingleton(settings);
        services.AddSingleton<YavscApiClient>(api);
        services.AddSingleton<IYavscApiClient>(api);
        services.AddSingleton<AppUpdateService>();
        services.AddSingleton(client);
        services.AddSingleton(circleClient);
        services.AddSingleton(blogAclClient);
        services.AddSingleton(userSearchClient);
        services.AddSingleton(activityClient);
        services.AddSingleton(billingClient);
        services.AddSingleton(estimateClient);
        services.AddSingleton(invoicesClient);
        services.AddSingleton(frontClient);
        services.AddSingleton(resourceUsageClient);
        services.AddSingleton(new ResourceSubscriptionsApiClient(api, () => settings.Authentication.Authority));
        services.AddSingleton(administrationClient);
        services.AddSingleton(notificationsClient);
        services.AddSingleton(podcastClient);
        services.AddTransient<PodcastsPageViewModel>();
        services.AddSingleton(userFilesClient);
        services.AddSingleton<IReverseGeocodingService>(reverseGeocoding);
        services.AddSingleton<IUserDirectory>(userDirectory);
        services.AddSingleton<AboutPageViewModel>();
        services.AddSingleton<HomePageViewModel>();
        services.AddTransient<UserProfilePageViewModel>();
        services.AddTransient<SubscriptionsPageViewModel>();
        services.AddTransient<PerformerConfigurationPageViewModel>();
        services.AddTransient<AdministrationPageViewModel>();
        services.AddTransient<ResourceUsageReliefPageViewModel>();
        services.AddSingleton<SignaturePageViewModel>();
        services.AddSingleton<CirclesPageViewModel>();
        services.AddTransient<ContactsPageViewModel>();
        services.AddSingleton<ActivitiesPageViewModel>();
        services.AddTransient<SelectableHairPrestationItem>();
        services.AddSingleton<ScreenCaptureViewModel>();
        services.AddSingleton<ScreenCaptureView>();
        // Dialogs (modal-light pages): the ViewLocator resolves
        // them when a caller pushes a PostAclDialogViewModel or
        // AddCircleMemberDialogViewModel via App.PushPageAsync.
        // App.PushPageAsync overwrites the page's DataContext with
        // the caller-built VM, so the parameterless ctor is enough
        // here — the parametrised ctors stay for direct test wiring.
        services.AddTransient<PostAclDialog>();
        services.AddTransient<AddCircleMemberDialog>();
        services.AddTransient<ConfirmationDialog>();
        // Authentication state survives page navigation and Android activity recreation.
        var sessionStatus = new SessionStatusViewModel { Api = api };
        sessionStatus.Refresh();
        services.AddSingleton(sessionStatus);
        services.AddSingleton<BlogsViewModel>();
        return services.BuildServiceProvider();
    }
}
