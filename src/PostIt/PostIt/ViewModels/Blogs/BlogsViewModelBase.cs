using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using PostIt.Services;
using Yavsc.Api.Client;
using Yavsc.Blogspot;

namespace PostIt.ViewModels.Blogs;

public partial class BlogsViewModelBase : ViewModelBase
{
    public BlogsViewModelBase(BlogApiClient? blogClient, Settings settings, string title)
    {
        BlogClient = blogClient; 
        this.SettingsModel = settings ?? throw new ArgumentNullException(nameof(settings));
        this.WindowTitle = title ?? throw new ArgumentNullException(nameof(title));
        this.SearchText = settings.SearchText;
    }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial Settings SettingsModel { get; protected set; }

    protected bool _preserveDraft;
    public bool IsLoaded { get; protected set; }

    [ObservableProperty]
    public partial string SearchText { get; set; }

    /// <summary>Window/tab title. Cosmetic — bound by
    /// <c>MainPage.axaml</c> if at all. Not the post title.</summary>
    [ObservableProperty]
    public partial string WindowTitle { get; set; }


    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReaderArticle))]
    [NotifyPropertyChangedFor(nameof(ReaderAuthor))]
    [NotifyPropertyChangedFor(nameof(ReaderPhoto))]
    public partial BlogPostDto? SelectedPost { get; set; }

    public string ReaderArticle => SelectedPost?.Article ?? string.Empty;
    public string ReaderAuthor => SelectedPost?.Author?.UserName ?? string.Empty;
    public string ReaderTitle => SelectedPost?.Title ?? string.Empty;
    public string? ReaderPhoto
    {
        get
        {
            var photo = SelectedPost?.Photo;
            if (string.IsNullOrWhiteSpace(photo)) return null;
            try
            {
                return BlogResourceService.Resolve(
                    photo,
                    SettingsModel.Authentication.Authority,
                    ReaderAuthor).AbsoluteUri;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UriFormatException)
            {
                return null;
            }
        }
    }
    public DateTime? ReaderDateModified => SelectedPost?.DateModified;

    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    [ObservableProperty]
    public partial string? ReaderBaseUrl { get; protected set; }

    partial void OnSelectedPostChanged(BlogPostDto? value)
        => OnSelectedPostChangedCore(value);

    protected virtual void OnSelectedPostChangedCore(BlogPostDto? value)
    {
        UpdateReader();
        if (!_preserveDraft)
            IsEditing = false;
    }

    /// <summary>
    /// API surface that hits the Yavsc.Blogs deployment at
    /// <see cref="Settings.ApiUrl"/>. Owned and constructed by
    /// <c>App.axaml.cs</c> so the same client (and its token store)
    /// is shared with the login flow.
    /// </summary>
    public BlogApiClient? BlogClient { get; }




    protected void UpdateReader()
    {
        string? baseUrl = null;
        if (SelectedPost is not null && !string.IsNullOrWhiteSpace(ReaderAuthor))
        {
            try
            {
                baseUrl = BlogResourceService.GetUserBaseUri(
                    SettingsModel.Authentication.Authority, ReaderAuthor).AbsoluteUri;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UriFormatException)
            {
                NotificationService.Instance.PostError($"Impossible de résoudre les ressources du billet : {ex.Message}");
            }
        }
        ReaderBaseUrl = baseUrl;
        OnPropertyChanged(nameof(SelectedPost));
        OnPropertyChanged(nameof(ReaderArticle));
        OnPropertyChanged(nameof(ReaderAuthor));
        OnPropertyChanged(nameof(ReaderTitle));
        OnPropertyChanged(nameof(ReaderPhoto));
        OnPropertyChanged(nameof(ReaderDateModified));
    }



    partial void OnIsBusyChanged(bool value) => UpdateCommandStates();
   


    protected virtual void UpdateCommandStates()
    {
    }

     protected async Task ExecuteAsync(Func<Task> action)
    {
        try
        {
            IsBusy = true;
            NotificationService.Instance.PostInfo("Traitement en cours...");
            await action();
        }
        catch (Exception ex)
        {
            NotificationService.Instance.PostError($"Erreur: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public override bool CanNavigateNext { get; protected set; }
    public override bool CanNavigatePrevious { get; protected set; }

}
