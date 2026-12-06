using Yavsc.Api.Client;
using AvaloniaEdit.Document;
using PostIt.Services;
using System;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using Yavsc.Blogspot;
using System.Collections.Specialized;
using Yavsc.Server.Helpers;
using Yavsc.Abstract.Files;
using CommunityToolkit.Mvvm.Input;
using System.Threading.Tasks;
using System.Linq;
using System.Collections.Generic;

namespace PostIt.ViewModels.Blogs;

public partial class ArticleEditorViewModel : BlogsViewModelBase
{

    [ObservableProperty]
    private bool _ShowPreview;

    protected readonly Dictionary<string, string> _pendingAttachmentLinks = new();

    /// <summary>Editor buffer for the post's publication state.
    /// Reflects the server-side <c>IsPublished</c> flag (the
    /// existence of a row in <c>BlogSpotPublication</c>) and
    /// is pushed to the server via
    /// <see cref="BlogApiClient.SetPublishAsync"/> on explicit
    /// toggle — it is NOT included in the regular Save
    /// payload, mirroring the wire contract where
    /// <c>BlogPostDto</c> doesn't carry <c>Publish</c> as a
    /// mutable field. Toggling is its own action.</summary>
    [ObservableProperty]
    private bool _DraftIsPublished = false;

    [ObservableProperty]
    private  bool _IsDraftModified = false;

    [ObservableProperty]
    private  ObservableCollection<BlogUploadFile>? _DraftAttachments;


    private string _savedTitle = string.Empty;
    private string _savedArticle = string.Empty;

    private TextDocument? _draftArticleDocument;
    private readonly Action<BlogPostDto>? _postSaved;

    public TextDocument? DraftArticleDocument
    {
        get => _draftArticleDocument;
        set
        {
            if (ReferenceEquals(_draftArticleDocument, value))
            {
                return;
            }

            if (_draftArticleDocument is not null)
            {
                _draftArticleDocument.TextChanged -= DraftArticleDocument_TextChanged;
            }

            _draftArticleDocument = value;

            if (_draftArticleDocument is not null)
            {
                _draftArticleDocument.TextChanged += DraftArticleDocument_TextChanged;
            }

            OnPropertyChanged(nameof(DraftArticleDocument));
            UpdateDraftModified();
        }
    }

    public ArticleEditorViewModel()
        : this(null, new Settings())
    {
    }

    public ArticleEditorViewModel(
        BlogApiClient? blogClient,
        Settings settings,
        BlogPostDto? post = null,
        Action<BlogPostDto>? postSaved = null)
        : base(blogClient, settings, "Editeur")
    {
        _postSaved = postSaved;
        Init(settings);
        IsEditing = true;
        if (post is not null)
        {
            SelectedPost = post;
            OnSelectedPostChangedCore(post);
        }
    }

    private void Init(Settings settings)
    {
        DraftAttachments = new ObservableCollection<BlogUploadFile>();
        DraftAttachments.CollectionChanged += DraftAttachments_CollectionChanged;
        DraftTitle = string.Empty;
        DraftArticle = string.Empty;
        DraftIsPublished = false;
        ShowPreview = false;
        MarkDraftSaved();
    }

    private void DraftArticleDocument_TextChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(DraftArticle));
        UpdateDraftModified();
    }
    protected void UpdateDraftModified()
    {
        IsDraftModified = !string.Equals(DraftTitle ?? string.Empty, _savedTitle, StringComparison.Ordinal)
            || !string.Equals(DraftArticle ?? string.Empty, _savedArticle, StringComparison.Ordinal)
            || (DraftAttachments?.Count ?? 0) > 0;
    }

    protected void MarkDraftSaved(string? title=null, string? article=null)
    {
        _savedTitle = title ?? string.Empty;
        _savedArticle = article ?? string.Empty;
        UpdateDraftModified();
    }

    /// <summary>Editor buffer for the post title. Bound TwoWay to
    /// the title <c>TextBox</c> in <c>MainPage.axaml</c>. The Save
    /// command reads from this buffer (not from
    /// <see cref="SelectedPost"/>) so that typing into a freshly
    /// mounted editor (no post selected yet) is captured. With the
    /// previous "{Binding SelectedPost.Title}" binding, the user's
    /// keystrokes were silently dropped whenever
    /// <c>SelectedPost was null</c>, which made the editor a trap
    /// and caused Save to POST a <c>BlogPostDto</c> with an empty
    /// title — hence the 400 "The Title field is required".</summary>
    [ObservableProperty]
    private string? _DraftTitle;


    /// <summary>Editor buffer for the post body. Same pattern as
    /// <see cref="DraftTitle"/>.</summary>
    public string? DraftArticle
    {
        get => DraftArticleDocument?.Text ?? null;
        set
        {
            var currentText = DraftArticleDocument?.Text;
            if (string.Equals(currentText, value, StringComparison.Ordinal))
            {
                OnPropertyChanged(nameof(DraftArticle));
                return;
            }

            OnPropertyChanging(nameof(DraftArticle));
            try
            {
                DraftArticleDocument = value is not null ? new TextDocument(value) : null;
            }
            catch (Exception ex)
            {
                NotificationService.Instance.PostError($"Error setting DraftArticleDocument: {ex.Message}");
                // Handle any exceptions that might occur when setting the DraftArticleDocument
            }
            OnPropertyChanged(nameof(DraftArticle));
        }
    }


    protected override void OnSelectedPostChangedCore(BlogPostDto? value)
    {
        UpdateReader();
        if (_preserveDraft) return;
        // Mirror the selection into the editor buffer so the
        // XAML-bound TextBox/TextEditor show the right content
        // when the user clicks a post in the list. When the
        // selection is cleared (e.g. after a successful create
        // rebinds to the server-issued record, or Delete
        // nulls it out), the buffer is reset so the editor
        // doesn't show stale content.
        DraftTitle = value?.Title ?? string.Empty;
        DraftArticle = value?.Article ?? string.Empty;
        // Mirror publication state too. Defaults to false on
        // null selection so a fresh draft starts unpublished.
        DraftIsPublished = value?.IsPublished ?? false;
        DraftAttachments?.Clear();
        _pendingAttachmentLinks.Clear();
        MarkDraftSaved();
        UpdateCommandStates();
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

    private static string EscapePathSegment(string segment)
        => Uri.EscapeDataString(segment);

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

    private void MarkDraftSaved()
        => MarkDraftSaved(DraftTitle, DraftArticle);


    // Save's CanExecute depends on the buffer: the button must
    // enable as soon as the user has typed a non-whitespace
    // title, regardless of whether a post is selected.
    partial void OnDraftTitleChanged(string? value)
    {
        UpdateCommandStates();
        UpdateDraftModified();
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
            var attachments = DraftAttachments?.ToArray();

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
                    DraftAttachments?.Clear();
                    MarkDraftSaved(savedTitle, savedArticle);
                    _postSaved?.Invoke(created);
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
                DraftAttachments?.Clear();
                MarkDraftSaved(update.Title, update.Article);
                _postSaved?.Invoke(SelectedPost);
            }

            UpdateReader();
        });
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
   
    protected override void UpdateCommandStates()
    {
        base.UpdateCommandStates();
        SaveCommand.NotifyCanExecuteChanged();
    }
}