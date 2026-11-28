using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using PostIt.Services;
using Yavsc.Api.Client;
using Yavsc.Blogspot;

namespace PostIt.ViewModels;

public partial class BlogsViewModelBase : ViewModelBase
{

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial Settings SettingsModel { get; protected set; }

    protected bool _preserveDraft;
    protected readonly Dictionary<string, string> _pendingAttachmentLinks = new();
    public bool IsLoaded { get; protected set; }

    [ObservableProperty]
    public partial string SearchText { get; set; }

    [ObservableProperty]
    public partial ObservableCollection<BlogPostDto> Posts { get; set; }

    /// <summary>Window/tab title. Cosmetic — bound by
    /// <c>MainPage.axaml</c> if at all. Not the post title.</summary>
    [ObservableProperty]
    public partial string WindowTitle { get; set; }


    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReaderArticle))]
    [NotifyPropertyChangedFor(nameof(ReaderAuthor))]
    public partial BlogPostDto? SelectedPost { get; set; }

    public string ReaderArticle => SelectedPost?.Article ?? string.Empty;
    public string ReaderAuthor => SelectedPost?.Author?.UserName ?? string.Empty;
    public string ReaderTitle => SelectedPost?.Title ?? string.Empty;
    public DateTime? ReaderDateModified => SelectedPost?.DateModified;

    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    [ObservableProperty]
    public partial string? ReaderBaseUrl { get; protected set; }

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
    public partial string DraftTitle { get; set; }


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
    public partial bool DraftIsPublished { get; set; }

    [ObservableProperty]
    public partial bool IsDraftModified { get; protected set; }

    [ObservableProperty]
    public partial ObservableCollection<BlogPostDto> FilteredPosts { get; set; }

    [ObservableProperty]
    public partial ObservableCollection<BlogUploadFile> DraftAttachments { get; set; }


    private string _savedTitle = string.Empty;
    private string _savedArticle = string.Empty;

    private TextDocument? _draftArticleDocument;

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

    partial void OnSearchTextChanged(string value)
    {
        if (SettingsModel is not null && SettingsModel.SearchText != value)
        {
            SettingsModel.SearchText = value;
        }
        ApplyFilter();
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
        OnPropertyChanged(nameof(ReaderDateModified));
    }


    partial void OnSelectedPostChanged(BlogPostDto? value)
    {
        UpdateReader();
        if (!_preserveDraft)
            IsEditing = false;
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
        DraftAttachments.Clear();
        _pendingAttachmentLinks.Clear();
        MarkDraftSaved();
        UpdateCommandStates();
    }

    partial void OnIsBusyChanged(bool value) => UpdateCommandStates();
   


    protected virtual void UpdateCommandStates()
    {
    }

    private void MarkDraftSaved()
        => MarkDraftSaved(DraftTitle, DraftArticle);


    // Save's CanExecute depends on the buffer: the button must
    // enable as soon as the user has typed a non-whitespace
    // title, regardless of whether a post is selected.
    partial void OnDraftTitleChanged(string value)
    {
        UpdateCommandStates();
        UpdateDraftModified();
    }

    public override bool CanNavigateNext { get; protected set; }
    public override bool CanNavigatePrevious { get; protected set; }

}
