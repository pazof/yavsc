using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Yavsc.Blogspot;
using Yavsc.Api.Client;
using Avalonia.Controls;
using PostIt.Services;
using PostIt.ViewModels.Capture;

namespace PostIt.ViewModels.Blogs;

public partial class BlogsViewModel : BlogsViewModelBase
{

    [ObservableProperty]
    private ObservableCollection<BlogPostDto> _Posts ;

    [ObservableProperty]
    private bool _isPaneOpen = true;


    [ObservableProperty]
    private ObservableCollection<BlogPostDto> _FilteredPosts ;

    [RelayCommand]
    private void TogglePane() => IsPaneOpen = !IsPaneOpen;
    private readonly BlogResourceService _resources = new();

    [RelayCommand]
    private async Task NewPost()
    {
        SelectedPost = null;
        IsEditing = true;
        ArticleEditorViewModel vm = new(BlogClient, SettingsModel, postSaved: ApplySavedPost);
        await vm.Push();
    }

    [RelayCommand]
    private async Task EditPost()
    {
        if (SelectedPost is null)
            return;
        ArticleEditorViewModel vm = new(BlogClient, SettingsModel, SelectedPost, ApplySavedPost);
        await vm.Push();
    }

    internal void ApplySavedPost(BlogPostDto savedPost)
    {
        var localPost = Posts.FirstOrDefault(post => post.Id == savedPost.Id);
        if (localPost is null)
        {
            Posts.Insert(0, savedPost);
        }
        else if (!ReferenceEquals(localPost, savedPost))
        {
            var index = Posts.IndexOf(localPost);
            Posts[index] = savedPost;
        }

        var filteredPost = FilteredPosts.FirstOrDefault(post => post.Id == savedPost.Id);
        if (filteredPost is not null)
            FilteredPosts[FilteredPosts.IndexOf(filteredPost)] = savedPost;
        else
            FilteredPosts.Insert(0, savedPost);

        SelectedPost = savedPost;
        UpdateReader();
    }

    [RelayCommand]
    private void ReadPost()
    {
        IsEditing = false;
        UpdateReader();
    }

    [RelayCommand]
    private async Task OpenResourceAsync(string? link)
    {
        try
        {
            IsBusy = true;
            var uri = BlogResourceService.Resolve(link ?? string.Empty,
                SettingsModel.Authentication.Authority, ReaderAuthor);
            if (BlogResourceService.IsUserResource(uri, SettingsModel.Authentication.Authority))
            {
                NotificationService.Instance.PostInfo("Détection du type de fichier...");
                var mime = await _resources.GetMimeTypeAsync(uri);
                if (mime.StartsWith("video/", StringComparison.OrdinalIgnoreCase)
                    && !OperatingSystem.IsBrowser() && !OperatingSystem.IsAndroid() && !OperatingSystem.IsIOS())
                {
                    await ((App)Application.Current!).PushPageAsync(new VideoPageViewModel(uri, mime));
                    NotificationService.Instance.PostInfo($"Vidéo : {mime}");
                    return;
                }
                NotificationService.Instance.PostInfo($"Ouverture dans le navigateur ({mime}).");
            }
            var topLevel = TopLevel.GetTopLevel(((App)Application.Current!).View!)
                ?? throw new InvalidOperationException("La fenêtre de l'application est indisponible.");
            if (!await topLevel.Launcher.LaunchUriAsync(uri))
                throw new InvalidOperationException("Le système n'a pas pu ouvrir ce lien.");
        }
        catch (Exception ex)
        {
            NotificationService.Instance.PostError($"Impossible d'ouvrir le lien : {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }


    [RelayCommand]
    internal async Task RefreshAsync()
    {
        await ExecuteAsync(async () =>
        {
            var posts = await BlogClient!.GetPostsAsync();
            Posts.Clear();
            foreach (var post in posts.OrderByDescending(p => p.DateModified))
            {
                Posts.Add(post);
            }
            ApplyFilter();
            NotificationService.Instance.PostInfo($"{Posts.Count} billet(s) chargé(s).");
        });
    }

    protected virtual void ApplyFilter()
    {
        if (Posts is null) return;

        var query = SearchText?.Trim();
        var filtered = string.IsNullOrWhiteSpace(query)
            ? Posts.OrderByDescending(p => p.DateModified)
            : Posts.Where(p => p.Title?.Contains(query, StringComparison.OrdinalIgnoreCase) == true
                || p.Article?.Contains(query, StringComparison.OrdinalIgnoreCase) == true
                || p.AuthorId?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)
                .OrderByDescending(p => p.DateModified);

        var selection = SelectedPost;
        if (selection is { Id: > 0, Author: null })
        {
            var hydratedSelection = Posts.FirstOrDefault(post =>
                post.Id == selection.Id && post.Author is not null);
            if (hydratedSelection is not null)
                selection = hydratedSelection;
        }

        var visiblePosts = filtered.Select(post => post.Id == selection?.Id ? selection! : post).ToArray();
        _preserveDraft = true;
        try
        {
            for (var i = FilteredPosts.Count - 1; i >= 0; i--)
            {
                if (!visiblePosts.Contains(FilteredPosts[i]))
                    FilteredPosts.RemoveAt(i);
            }
            for (var i = 0; i < visiblePosts.Length; i++)
            {
                var previousIndex = FilteredPosts.IndexOf(visiblePosts[i]);
                if (previousIndex < 0)
                    FilteredPosts.Insert(i, visiblePosts[i]);
                else if (previousIndex != i)
                    FilteredPosts.Move(previousIndex, i);
            }
            SelectedPost = selection;
        }
        finally
        {
            _preserveDraft = false;
        }
    }

    
    public void OnSearchTextChanged(string value)
    {
        if (SettingsModel is not null && SettingsModel.SearchText != value)
        {
            SettingsModel.SearchText = value;
        }
        ApplyFilter();
    }

    [RelayCommand]
    internal async Task DeleteAsync()
    {
        if (SelectedPost is null || SelectedPost.Id == 0)
        {
            NotificationService.Instance.PostWarning("Sélectionnez un billet existant avant suppression.");
            return;
        }

        var confirmed = await App.ConfirmAsync(
            "Supprimer ce billet ?",
            $"Le billet \"{SelectedPost.Title}\" sera supprimé définitivement.",
            confirmText: "Supprimer",
            cancelText: "Annuler");
        if (!confirmed)
            return;

        await ExecuteAsync(async () =>
        {
            await BlogClient!.DeletePostAsync(SelectedPost.Id);
            NotificationService.Instance.PostInfo($"Billet {SelectedPost.Id} supprimé.");
            SelectedPost = null;
            await RefreshPostsAsync();
        });
    }


    /// <summary>
    /// DEV ONLY: open the signature capture page. The production
    /// entry point is a SignalR push from Yavsc.Org ("devis
    /// received, sign here"); this command is the dev-time
    /// shortcut to reach the page without that infrastructure.
    /// Aligned on the same VM-first navigation pattern as
    /// <see cref="OpenSettings"/>: the VM resolves the target VM
    /// through <see cref="Services"/>, the <c>ViewLocator</c> picks
    /// the matching <c>Control</c> at bind time. No
    /// <c>Click</code> handler, no <c>App.ServiceProvider</c>
    /// access from the view layer.
    /// </summary>
    [RelayCommand]
    internal async Task OpenSignatureDevAsync()
    {
        await ((App)App.Current!).PushPageAsync(SignatureModel).ConfigureAwait(true);
    }


    [RelayCommand(CanExecute = nameof(CanManageAcl))]
    public async Task ManageAclAsync()
    {
        if (SelectedPost is null)
        {
            NotificationService.Instance.PostWarning("Sélectionnez un billet existant avant de gérer l'ACL.");
            return;
        }

        var postForAcl = SelectedPost;
        try
        {
            var detailed = await BlogClient!.GetPostAsync(SelectedPost.Id).ConfigureAwait(true);
            if (detailed is not null)
            {
                postForAcl = detailed;
                SelectedPost = detailed;
            }
        }
        catch
        {
            // Keep the dialog usable even if the detail refresh fails.
        }

        await ((App)App.Current!).PushPageAsync(GetACLViewModel(postForAcl)).ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task OpenCirclesAsync()
    {
        var circlesVm = ResolveServices().GetRequiredService<CirclesPageViewModel>();
        await ((App)App.Current!).PushPageAsync(circlesVm).ConfigureAwait(true);
    }

    private ViewModelBase GetACLViewModel(BlogPostDto selectedPost)
    {
        var sp = ResolveServices();
        var aclClient = sp.GetRequiredService<BlogAclApiClient>();
        var circleClient = sp.GetRequiredService<CircleApiClient>();
        return new PostAclDialogViewModel(selectedPost, aclClient, circleClient);
    }


    /// <summary>
    /// DI container the VM uses to resolve navigation targets
    /// (other ViewModels) when the user clicks a toolbar button
    /// that opens a sub-screen. Owned by <c>App.ServiceProvider</c>
    /// in production; injected directly in tests. The VM resolves
    /// <em>ViewModels</em> via this provider, never Views — the
    /// actual <see cref="Control"/> to push is decided by
    /// <see cref="ViewLocator"/> at bind time, per CONTRIBUTING.md
    /// §"Navigation (PostIt)".
    /// </summary>
    public IServiceProvider? Services { get; }

    private SignaturePageViewModel? _signatureModel;

    /// <summary>
    /// Resolved on first access. Lazy so the test path (which
    /// never pushes <c>SignaturePage</c>) does not require a
    /// fully-built DI graph just to construct the VM. Mirrors the
    /// pattern of <see cref="SettingsModel"/> for the Settings case.
    /// </summary>
    public SignaturePageViewModel SignatureModel =>
        _signatureModel ??= ResolveSignatureModel();

    private SignaturePageViewModel ResolveSignatureModel()
    {
        var sp = ResolveServices();
        return sp.GetRequiredService<SignaturePageViewModel>();
    }

    private IServiceProvider ResolveServices()
    {
        return Services ?? (Application.Current as App)?.ServiceProvider ??
            throw new InvalidOperationException(
                "No IServiceProvider available for navigation. Inject one in tests " +
                "or ensure App.ServiceProvider is initialized in production.");
    }


#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider adding the 'required' modifier or declaring as nullable.
    public BlogsViewModel() : base(null, new Settings(), "Blogs, l'index")
#pragma warning restore CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider adding the 'required' modifier or declaring as nullable.
    {
        Init(SettingsModel);
        ScreenCaptureViewModel = Platform.IsScreenCaptureSupported ? new ScreenCaptureViewModel() : null;
    }

    private void Init(Settings? settings)
    {
        Posts = new ObservableCollection<BlogPostDto>();
        FilteredPosts = new ObservableCollection<BlogPostDto>();
        SelectedPost = null;
        IsBusy = false;
        NotificationService.Instance.PostInfo("Prêt.");
        SettingsModel = settings ?? new Settings();
        SearchText = SettingsModel.SearchText;
        WindowTitle = App.AppName;
        IsLoaded = false;
        // Production path: DI injects the canonical Settings singleton
        // and we use it as-is. Test path: tests call this constructor
        // without a Settings argument; we fall back to a fresh
        // instance so the fixture can build a self-contained VM.
        // The previous "?? new Settings()" silently worked in prod
        // too, which is what allowed a second Settings instance to
        // race the singleton and crash the postit://callback binding
        // sink; that crash is fixed in Settings.OnPropertyChanged
        // (thread-safe dispatcher marshalling) so the duplicate
        // instance is now merely wasteful, not dangerous.

        SettingsModel.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(SettingsModel.SearchText))
            {
                SearchText = SettingsModel.SearchText;
                ApplyFilter();
            }
        };

    }

    private bool CanDelete() => SelectedPost is not null && SelectedPost.Id != 0 && !IsBusy;
    private bool CanManageAcl() => SelectedPost is not null && SelectedPost.Id != 0 && !IsBusy;

    /// <summary>
    /// Test-friendly constructor: caller supplies a pre-built
    /// <see cref="BlogApiClient"/>. Production code uses the
    /// (Settings, BlogApiClient) overload below.
    /// </summary>
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider adding the 'required' modifier or declaring as nullable.
    public BlogsViewModel(BlogApiClient blogClient, Settings? settings = null, IServiceProvider? services = null,
#pragma warning restore CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider adding the 'required' modifier or declaring as nullable.
#pragma warning disable CS8604 // Possible null reference argument.
        BlogResourceService? resources = null): base(blogClient, settings, "Blogs, l'index")
#pragma warning restore CS8604 // Possible null reference argument.
    {
        WindowTitle = "Blog";
        SettingsModel = new Settings();
        Services = services;
        _resources = resources ?? new BlogResourceService();
        Init(settings);
        ScreenCaptureViewModel = Platform.IsScreenCaptureSupported && services is not null
            ? services.GetService<ScreenCaptureViewModel>()
            : null;
    }


    private async Task RefreshPostsAsync()
    {
        var posts = await BlogClient!.GetPostsAsync();
        Posts.Clear();
        foreach (var post in posts.OrderByDescending(p => p.DateModified))
        {
            Posts.Add(post);
        }
        ApplyFilter();

    }


    internal async Task InitializeAsync()
    {
        if (!IsLoaded)
        {
            await RefreshAsync();
            IsLoaded = true;
        }
    }

  

    protected override void UpdateCommandStates()
    {
        base.UpdateCommandStates();
        RefreshCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

        [RelayCommand]
        public async Task ToggleScreencast()
        {
            if (ScreenCaptureViewModel != null)
                await ScreenCaptureViewModel.ToggleRecordingAsync();
        }

        [ObservableProperty]
        public partial ScreenCaptureViewModel? ScreenCaptureViewModel { get; set; } = null;

        public bool IsScreencastRecording
        { get => ScreenCaptureViewModel?.IsRecording ?? false;
         set {  if (ScreenCaptureViewModel != null && value != ScreenCaptureViewModel.IsRecording)
                    if (value && !ScreenCaptureViewModel.IsRecording || !value && ScreenCaptureViewModel.IsRecording)
                _ = ScreenCaptureViewModel.ToggleRecordingAsync();
         }
        }

}
