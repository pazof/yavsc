using System;
using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Microsoft.Extensions.DependencyInjection;
using PostIt.ViewModels;
using PostIt.ViewModels.Commands;
using PostIt.ViewModels.Chat;
using PostIt.Views;
using PostIt.Views.Blogs;
using PostIt.Views.Chat;
using PostIt.Views.Commands;
using PostIt.ViewModels.Capture;
using PostIt.Views.Video;
using PostIt.ViewModels.Blogs;

namespace PostIt;

/// <summary>
/// Given a view model, returns the corresponding view if possible.
/// </summary>
[RequiresUnreferencedCode(
    "Default implementation of ViewLocator involves reflection which may be trimmed away.",
    Url = "https://docs.avaloniaui.net/docs/concepts/view-locator")]
public class ViewLocator : IDataTemplate
{

    public Control Build(object? data)
    {
        try
        {
            return BuildCore(data);
        }
        catch (Exception ex)
        {
            return new TextBlock { Text = $"ViewLocator threw: {ex}" };
        }
    }


    private Control BuildCore(object? data)
    {
        var app = App.Current as App;
        var services = app!.ServiceProvider!;
        return data switch
        {
            ArticleEditorViewModel => services.GetRequiredService<Editor>(),
            ScreenCaptureViewModel => services.GetRequiredService<ScreenCaptureView>(),
            BlogsViewModel => services.GetRequiredService<BlogsPage>(),
            VideoPageViewModel => services.GetRequiredService<VideoPage>(),
            ReplayEditorPageViewModel => services.GetRequiredService<ReplayEditorPage>(),
            PodcastPreparationViewModel => services.GetRequiredService<PodcastPreparationPage>(),
            PodcastLiveViewModel => services.GetRequiredService<PodcastLivePage>(),
            PodcastReplaysViewModel => services.GetRequiredService<PodcastReplaysPage>(),
            PodcastsPageViewModel => services.GetRequiredService<PodcastsPage>(),
            Settings => services.GetRequiredService<SettingsPage>(),
            AboutPageViewModel => services.GetRequiredService<AboutPage>(),
            HomePageViewModel => services.GetRequiredService<HomePage>(),
            ActivitiesPageViewModel => services.GetRequiredService<ActivitiesPage>(),
            CommandFormsPageViewModel => services.GetRequiredService<CommandFormsPage>(),
            BrushViewModel => services.GetRequiredService<BrushPage>(),
            RdvViewModel => services.GetRequiredService<RdvPage>(),
            PhysicalAddressViewModel => services.GetRequiredService<AddressEditorPage>(),
            SignaturePageViewModel => services.GetRequiredService<SignaturePage>(),
            AddCircleMemberDialogViewModel => services.GetRequiredService<AddCircleMemberDialog>(),
            ConfirmationDialogViewModel => services.GetRequiredService<ConfirmationDialog>(),
            CirclesPageViewModel => services.GetRequiredService<CirclesPage>(),
            ContactsPageViewModel => services.GetRequiredService<ContactsPage>(),
            PostAclDialogViewModel => services.GetRequiredService<PostAclDialog>(),
            BillingQueriesPageViewModel => services.GetRequiredService<BillingQueriesPage>(),
            BillingQueryDetailsPageViewModel => services.GetRequiredService<BillingQueryDetailsPage>(),
            ProviderOngoingRequestsPageViewModel => services.GetRequiredService<ProviderOngoingRequestsPage>(),
            EstimateEditionPageViewModel => services.GetRequiredService<EstimateEditionPage>(),
            EstimateListPageViewModel => services.GetRequiredService<EstimateListPage>(),
            EstimateValidationPageViewModel => services.GetRequiredService<EstimateValidationPage>(),
            MyFilesViewModel => services.GetRequiredService<MyFilesPage>(),
            UserProfilePageViewModel => services.GetRequiredService<UserProfilePage>(),
            SubscriptionsPageViewModel => services.GetRequiredService<SubscriptionsPage>(),
            PerformerConfigurationPageViewModel => services.GetRequiredService<PerformerConfigurationPage>(),
            AdministrationPageViewModel => services.GetRequiredService<AdministrationPage>(),
            ResourceUsageReliefPageViewModel => services.GetRequiredService<ResourceUsageReliefPage>(),
            ChatViewModel => services.GetRequiredService<ChatPage>(),
            AudioCallPageViewModel => services.GetRequiredService<CallPage>(),
            CallPageViewModel => services.GetRequiredService<CallPage>(),
            null => new TextBlock { Text = "No view for <null>" },
            _ => new TextBlock { Text = $"No view for {data.GetType().Name}" }
        };
    }

    public bool Match(object? data) => data is ViewModelBase;
}
