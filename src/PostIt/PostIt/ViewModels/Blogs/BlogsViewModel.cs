using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Yavsc.Blogspot;
using Yavsc.Api.Client;
using Yavsc.Abstract.Files;
using Yavsc.Server.Helpers;
using AvaloniaEdit.Document;
using Avalonia.Controls;
using PostIt.Services;
using PostIt.ViewModels.Capture;

namespace PostIt.ViewModels;

public partial class BlogsViewModel : BlogsViewModelBase
{

    private readonly BlogResourceService _resources = new();

    [RelayCommand]
    private void NewPost()
    {
        if (IsDraftModified)
        {
            NotificationService.Instance.PostWarning("Enregistrez vos modifications avant de créer un autre billet.");
            return;
        }
        SelectedPost = null;
        DraftTitle = string.Empty;
        DraftArticle = string.Empty;
        DraftAttachments.Clear();
        _pendingAttachmentLinks.Clear();
        DraftIsPublished = false;
        MarkDraftSaved();
        IsEditing = true;
    }

    [RelayCommand]
    private void EditPost() => IsEditing = true;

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


    [ObservableProperty]
    public partial bool ShowPreview { get; set; }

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

    [RelayCommand(CanExecute = nameof(CanSave))]
    internal async Task SaveAsync()
    {
        // The button is already disabled when the title is empty
        // (see CanSave), but the test path (and any programmatic
        // ICommand.Execute) bypasses CanExecute, so we still
        // guard here. Better to no-op with a status message
        // than to send a request the server will reject.
        if (string.IsNullOrWhiteSpace(DraftTitle))
        {
            NotificationService.Instance.PostWarning("Le titre est obligatoire.");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var attachments = DraftAttachments.ToArray();

            if (SelectedPost is null || SelectedPost.Id == 0)
            {
                var draft = new BlogPostDto
                {
                    Title = DraftTitle,
                    Article = DraftArticle ?? string.Empty,
                    DateCreated = DateTime.UtcNow,
                    DateModified = DateTime.UtcNow,
                    IsPublished = DraftIsPublished
                };
                var savedTitle = draft.Title;
                var savedArticle = draft.Article;
                var created = await BlogClient!.CreatePostAsync(draft, attachments);
                if (created is not null)
                {
                    _preserveDraft = true;
                    try
                    {
                        SelectedPost = created;
                    }
                    finally
                    {
                        _preserveDraft = false;
                    }

                    if (ResolvePendingAttachmentLinks(created))
                    {
                        var linkUpdate = new BlogPostDto
                        {
                            Id = created.Id,
                            AuthorId = created.AuthorId,
                            Photo = created.Photo,
                            Title = DraftTitle,
                            Article = DraftArticle ?? string.Empty,
                            DateCreated = created.DateCreated,
                            DateModified = DateTime.UtcNow,
                        };
                        savedTitle = linkUpdate.Title;
                        savedArticle = linkUpdate.Article;
                        await BlogClient.UpdatePostAsync(created.Id, linkUpdate);
                    }

                    created.Title = savedTitle;
                    created.Article = savedArticle;
                    NotificationService.Instance.PostInfo($"Billet {created.Id} créé.");
                    DraftAttachments.Clear();
                    MarkDraftSaved(savedTitle, savedArticle);
                }
                else
                    throw new InvalidOperationException("Le serveur n'a pas retourné le billet créé.");
            }
            else
            {
                var update = new BlogPostDto
                {
                    Id = SelectedPost.Id,
                    AuthorId = SelectedPost.AuthorId,
                    Photo = SelectedPost.Photo,
                    Title = DraftTitle,
                    Article = DraftArticle ?? string.Empty,
                    DateCreated = SelectedPost.DateCreated,
                    DateModified = DateTime.UtcNow,
                };
                await BlogClient!.UpdatePostAsync(SelectedPost.Id, update, attachments);
                SelectedPost.Title = update.Title;
                SelectedPost.Article = update.Article;
                NotificationService.Instance.PostInfo($"Billet {SelectedPost.Id} enregistré.");
                DraftAttachments.Clear();
                MarkDraftSaved(update.Title, update.Article);
            }

            await RefreshPostsAsync();
            UpdateReader();
        });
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
    /// Toggle the publication state of the currently selected
    /// post. Pushes the new state to
    /// <c>PUT /api/BlogApi/{id}/publish</c> and reflects it
    /// locally in <see cref="DraftIsPublished"/> + the
    /// selected post so the UI updates without a full
    /// refresh.
    ///
    /// <para>The toggle is its own action — separate from Save
    /// — because <c>Publish</c> is not part of the
    /// <c>BlogPostDto</c> payload. Bundling it into Save
    /// would require a wire-shape change and a second server
    /// overload; the dedicated endpoint keeps the wire
    /// contract clean.</para>
    /// </summary>
    public async Task SetPublishStateAsync(bool publish)
    {
        if (SelectedPost is null || SelectedPost.Id == 0)
        {
            NotificationService.Instance.PostWarning("Sélectionnez un billet existant pour changer sa publication.");
            return;
        }

        await ExecuteAsync(async () =>
        {
            // The checkbox updates DraftIsPublished before the command is
            // executed. Using the current bound value avoids the
            // double-toggle bug in which the UI has already flipped the
            // state and the command flips it again.
            await BlogClient!.SetPublishAsync(SelectedPost.Id, publish);
            DraftIsPublished = publish;
            // Mirror into the selected post so a subsequent
            // RefreshPostsAsync() doesn't blow away the
            // locally flipped state until the round-trip
            // re-hydrates it.
            SelectedPost.IsPublished = publish;
            NotificationService.Instance.PostInfo(publish
                ? $"Billet {SelectedPost.Id} publié."
                : $"Billet {SelectedPost.Id} remis en brouillon.");
        });
    }

    [RelayCommand]
    internal async Task TogglePublishAsync()
    {
        await SetPublishStateAsync(DraftIsPublished);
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
    /// API surface that hits the Yavsc.Blogs deployment at
    /// <see cref="Settings.ApiUrl"/>. Owned and constructed by
    /// <c>App.axaml.cs</c> so the same client (and its token store)
    /// is shared with the login flow.
    /// </summary>
    public BlogApiClient? BlogClient { get; }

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


    public BlogsViewModel()
    {
        WindowTitle = "Blog";
        SettingsModel = new Settings();
        Init(SettingsModel);
        BlogClient = null;
        ScreenCaptureViewModel = Platform.IsScreenCaptureSupported ? new ScreenCaptureViewModel() : null;
    }

    private void Init(Settings? settings)
    {
        Posts = new ObservableCollection<BlogPostDto>();
        FilteredPosts = new ObservableCollection<BlogPostDto>();
        DraftAttachments = new ObservableCollection<BlogUploadFile>();
        DraftAttachments.CollectionChanged += DraftAttachments_CollectionChanged;
        SelectedPost = null;
        IsBusy = false;
        NotificationService.Instance.PostInfo("Prêt.");
        SettingsModel = settings ?? new Settings();
        SearchText = SettingsModel.SearchText;
        ShowPreview = false;
        WindowTitle = App.AppName;
        DraftTitle = string.Empty;
        DraftArticle = string.Empty;

        DraftIsPublished = false;
        MarkDraftSaved();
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

    /// <summary>Save is enabled as soon as the user has typed
    /// a non-whitespace title in the editor, regardless of
    /// whether a post is selected. The "no selection" case is
    /// the create-new-post path; the "with selection" case is
    /// the update path. Both read from the editor buffer.
    /// Previously this also required <c>SelectedPost is not null</c>
    /// — which contradicted the create-new-post intent and
    /// forced the buggy "draft with empty title" branch.</summary>
    private bool CanSave() => !IsBusy && !string.IsNullOrWhiteSpace(DraftTitle);
    private bool CanDelete() => SelectedPost is not null && SelectedPost.Id != 0 && !IsBusy;
    private bool CanManageAcl() => SelectedPost is not null && SelectedPost.Id != 0 && !IsBusy;

    /// <summary>
    /// Test-friendly constructor: caller supplies a pre-built
    /// <see cref="BlogApiClient"/>. Production code uses the
    /// (Settings, BlogApiClient) overload below.
    /// </summary>
    public BlogsViewModel(BlogApiClient blogClient, Settings? settings = null, IServiceProvider? services = null,
        BlogResourceService? resources = null)
    {
        WindowTitle = "Blog";
        SettingsModel = new Settings();
        BlogClient = blogClient ?? throw new ArgumentNullException(nameof(blogClient)); ;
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


    private async Task ExecuteAsync(Func<Task> action)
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

    internal async Task InitializeAsync()
    {
        if (!IsLoaded)
        {
            await RefreshAsync();
            IsLoaded = true;
        }
    }

    private void DraftAttachments_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
        {
            foreach (BlogUploadFile attachment in e.NewItems)
            {
                var storedName = AbstractFileSystemHelpers.FilterFileName(attachment.FileName);
                string fileUrl;
                if (SelectedPost is { Id: > 0 } post)
                    fileUrl = AttachmentUrl(post, storedName);
                else
                {
                    fileUrl = $"postit-attachment:{Guid.NewGuid():N}";
                    _pendingAttachmentLinks.Add(fileUrl, storedName);
                }
                var article = DraftArticle ?? string.Empty;
                var markdownLine = $"- [{attachment.FileName}]({fileUrl})";
                if (!article.Contains(markdownLine, StringComparison.Ordinal))
                {
                    var prefix = article.Length == 0 ? ""
                        : (article.EndsWith("\n", StringComparison.Ordinal) ? "\n" : "\n\n");
                    DraftArticle = article + prefix + markdownLine;
                }
            }
        }
        UpdateDraftModified();
    }

    private string AttachmentUrl(BlogPostDto post, string storedName)
    {
        var owner = post.Author?.UserName ?? post.AuthorId;
        if (string.IsNullOrWhiteSpace(owner))
            throw new InvalidOperationException("Le propriétaire du billet est nécessaire au lien du fichier.");
        return ResolveUserFileUrl(
            $"{EscapePathSegment(owner)}/blogs/{post.Id}/{EscapePathSegment(storedName)}");
    }

    private bool ResolvePendingAttachmentLinks(BlogPostDto post)
    {
        var article = DraftArticle ?? string.Empty;
        foreach (var link in _pendingAttachmentLinks)
            article = article.Replace($"({link.Key})", $"({AttachmentUrl(post, link.Value)})",
                StringComparison.Ordinal);
        var changed = article != DraftArticle;
        if (changed) DraftArticle = article;
        _pendingAttachmentLinks.Clear();
        return changed;
    }

    private string ResolveUserFileUrl(string relativePath)
    {
        var authority = SettingsModel?.Authentication?.Authority;
        if (!string.IsNullOrWhiteSpace(authority)
            && Uri.TryCreate(authority, UriKind.Absolute, out var baseUri))
        {
            return FileServerUrlHelpers.GetUserFilesUri(baseUri, relativePath).AbsoluteUri;
        }

        return $"{Yavsc.Constants.UserFilesPath}/{relativePath}";
    }

    protected override void UpdateCommandStates()
    {
        RefreshCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    private static string EscapePathSegment(string segment)
        => Uri.EscapeDataString(segment);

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
