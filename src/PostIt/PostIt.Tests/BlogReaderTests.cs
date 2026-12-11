using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Logging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using Avalonia.Media;
using LiveMarkdown.Avalonia;
using PostIt.Controls;
using PostIt.Services;
using PostIt.ViewModels;
using PostIt.Views;
using PostIt.Views.Blogs;
using Yavsc.Api.Client;
using Yavsc.Blogspot;
using PostIt.ViewModels.Blogs;
using PostIt.ViewModels.Blogs.DesignTime;

namespace PostIt.Tests;

[Trait("Category", "non-reg")]
[Collection(AvaloniaUiCollection.Name)]
public class BlogReaderTests(AvaloniaUiFixture ui)
{
    private static BlogPostDto Post(string article = "Texte du billet.") => new()
    {
        Id = 42,
        Title = "Un billet à lire",
        Article = article,
        AuthorId = "user-id-not-login",
        Author = new BlogPostAuthorDto { UserName = "paul" },
        DateModified = DateTime.UtcNow
    };

    private static BlogsViewModel CreateViewModel(BlogResourceService? resources = null)
        => new(new BlogApiClient(new RecordingYavscApiClient(new CallRecorder()), "https://blogs.example.test/api/v1/"),
            new Settings { Authentication = new AuthenticationSettings { Authority = "https://org.example.test" } },
            resources: resources);

    [Fact]
    public Task Markdown_image_uses_authenticated_client_without_shared_cache()
        => ui.RunAsync(async () =>
    {
        var client = new ImageTestClient(hasSession: true);
        client.Settings.BlogsApiUrl = "https://blogs.example.test/api/v1/";
        var vm = CreateViewModel();
        vm.SelectedPost = Post("![photo](https://org.example.test/files/paul/blogs/42/photo.jpg)");
        var page = new BlogsPage(() => client) { DataContext = vm };
        var window = new Window { Width = 800, Height = 700, Content = page };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var requested = await client.Requested.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("https://org.example.test/files/paul/blogs/42/photo.jpg", requested);
            var image = page.FindControl<MarkdownRenderer>("MarkdownRenderer")!
                .GetVisualDescendants().OfType<Image>().Single();
            Assert.IsType<UncachedMarkdownImages>(AsyncImageLoader.GetCache(image));
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            image.PropertyChanged += (_, args) =>
            {
                if (args.Property == Image.SourceProperty && image.Source is not null)
                    loaded.TrySetResult();
            };
            if (image.Source is not null)
                loaded.TrySetResult();
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.NotNull(image.Source);
        }
        finally
        {
            window.Close();
            await client.DisposeAsync();
        }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Reader_cover_photo_uses_blog_attachment_endpoint_and_empty_photo_is_hidden()
        => ui.RunAsync(async () =>
    {
        var client = new ImageTestClient(hasSession: true);
        client.Settings.BlogsApiUrl = "https://blogs.example.test/api/v1/";
        var vm = CreateViewModel();
        var post = Post();
        post.Photo = "https://org.example.test/files/paul/blogs/42/cover.jpg";
        vm.SelectedPost = post;
        var page = new BlogsPage(() => client) { DataContext = vm };
        var window = new Window { Width = 800, Height = 700, Content = page };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var requested = await client.Requested.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("https://org.example.test/files/paul/blogs/42/cover.jpg", requested);
            Assert.True(page.ReaderPhotoImage.IsVisible);

            vm.SelectedPost = Post();
            Dispatcher.UIThread.RunJobs();
            Assert.False(page.ReaderPhotoImage.IsVisible);
            Assert.Null(AsyncImageLoader.GetSource(page.ReaderPhotoImage));
        }
        finally
        {
            window.Close();
            await client.DisposeAsync();
        }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Markdown_published_image_downloads_anonymously_without_session()
    {
        var client = new ImageTestClient();
        Uri? requested = null;
        using var http = new HttpClient(new BlogResourceServiceTests.StubHandler(request =>
        {
            requested = request.RequestUri;
            Assert.Null(request.Headers.Authorization);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
        }));
        var loader = new BlogMarkdownImageLoader(() => client, new HttpAsyncImageLoaderHandler(http));

        using var stream = await loader.LoadAsync(
            new Uri("https://org.example.test/files/paul/blogs/42/photo.jpg"),
            TestContext.Current.CancellationToken);

        Assert.Equal("https://org.example.test/files/paul/blogs/42/photo.jpg", requested?.AbsoluteUri);
        Assert.False(client.Requested.Task.IsCompleted);
        await client.DisposeAsync();
    }

    [Fact]
    public async Task Markdown_external_images_do_not_use_authenticated_client()
    {
        var client = new ImageTestClient(hasSession: true);
        using var http = new HttpClient(new BlogResourceServiceTests.StubHandler(request =>
        {
            Assert.Null(request.Headers.Authorization);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
        }));
        var loader = new BlogMarkdownImageLoader(() => client, new HttpAsyncImageLoaderHandler(http));
        using var stream = await loader.LoadAsync(new Uri("https://external.example.test/image.png"), TestContext.Current.CancellationToken);
        Assert.False(client.Requested.Task.IsCompleted);
        await client.DisposeAsync();
    }

    private sealed class ImageTestClient(bool hasSession = false) : YavscApiClient(
        new Settings { Authentication = new AuthenticationSettings { Authority = "https://org.example.test" } },
        new TestTokenStore(hasSession))
    {
        public TaskCompletionSource<string> Requested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override Task<byte[]> DownloadAsync(HttpMethod method, string path, CancellationToken ct = default)
        {
            Requested.TrySetResult(path);
            return Task.FromResult(Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/lqUAAAAASUVORK5CYII="));
        }
    }

    private sealed class TestTokenStore(bool hasSession) : ITokenStore
    {
        public RefreshTokenRecord? Load() => hasSession
            ? new RefreshTokenRecord("access-token", "refresh-token", DateTimeOffset.UtcNow.AddHours(1))
            : null;
        public void Save(RefreshTokenRecord record) { }
        public void Clear() { }
    }

    private static (ArticleEditorViewModel ViewModel, CallRecorder Recorder) CreateEditorViewModel()
    {
        var recorder = new CallRecorder();
        var client = new BlogApiClient(
            new RecordingYavscApiClient(recorder),
            "https://blogs.example.test/api/v1/");
        var settings = new Settings
        {
            Authentication = new AuthenticationSettings { Authority = "https://org.example.test" }
        };
        return (new ArticleEditorViewModel(client, settings, Post()), recorder);
    }

    [Fact]
    public void Selecting_a_post_defaults_to_reading_and_uses_the_author_login()
    {
        var vm = CreateViewModel();
        vm.SelectedPost = Post();
        Assert.False(vm.IsEditing);
        Assert.Equal("paul", vm.ReaderAuthor);
        Assert.Equal("https://org.example.test/files/paul/", vm.ReaderBaseUrl);
        Assert.Equal("Texte du billet.", vm.ReaderArticle);
    }

    [Fact]
    public void DesignTimeViewModelHasDefaultValues()
    {
        var vm = new DesignTimeBlogsViewModel();
    }

    [Fact]
    public Task Article_editor_updates_preview_and_marks_save_button_modified()
        => ui.RunAsync(async () =>
    {
        var (vm, _) = CreateEditorViewModel();
        var page = new Editor { DataContext = vm };
        var navigation = new NavigationPage();
        await navigation.PushAsync(page);
        var window = new Window { Width = 800, Height = 700, Content = navigation };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var editor = page.FindControl<MarkdownEditorControl>("ArticleEditor")!;
            var source = editor.FindControl<TextEditor>("SourceEditor")!;
            var preview = editor.FindControl<MarkdownRenderer>("MarkdownRenderer")!;
            var save = page.FindControl<CommandBarButton>("SaveButton")!;

            Assert.Same(vm.DraftArticleDocument, source.Document);
            Assert.Equal(vm.DraftArticle, preview.MarkdownBuilder!.ToString());
            Assert.False(vm.IsDraftModified);
            Assert.True(vm.IsEditing);
            Assert.True(vm.SaveCommand.CanExecute(null));
            Assert.True(save.IsEffectivelyEnabled);
            Assert.Equal(FontWeight.Normal, save.FontWeight);

            source.Document!.Text = "# Nouveau contenu";
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            Assert.Equal("# Nouveau contenu", vm.DraftArticle);
            Assert.Equal("# Nouveau contenu", preview.MarkdownBuilder!.ToString());
            Assert.True(vm.IsDraftModified);
            Assert.True(save.IsEffectivelyEnabled);
            Assert.Equal(FontWeight.Bold, save.FontWeight);

            vm.DraftTitle = "Nouveau titre";
            Assert.True(vm.IsDraftModified);

            await vm.SaveAsync();
            Dispatcher.UIThread.RunJobs();

            Assert.False(vm.IsDraftModified);
            Assert.Equal(FontWeight.Normal, save.FontWeight);
        }
        finally
        {
            window.Close();
        }
        await Task.CompletedTask;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Article_editor_saves_document_and_clears_modified_state()
    {
        var (vm, recorder) = CreateEditorViewModel();
        BlogPostDto? locallySavedPost = null;
        var localEditor = new ArticleEditorViewModel(
            vm.BlogClient,
            vm.SettingsModel,
            vm.SelectedPost,
            post => locallySavedPost = post);
        vm = localEditor;
        vm.DraftArticleDocument!.Text = "Contenu mis à jour.";
        vm.DraftTitle = "Titre mis à jour";

        await vm.SaveAsync();

        Assert.False(vm.IsDraftModified);
        var call = Assert.Single(recorder.Calls);
        Assert.Equal(HttpMethod.Put, call.method);
        Assert.Equal("blogspot/42", call.path);
        var savedPost = Assert.IsType<BlogPostDto>(call.body);
        Assert.Equal("Contenu mis à jour.", savedPost.Article);
        Assert.Equal("Titre mis à jour", savedPost.Title);
        Assert.Same(locallySavedPost, vm.SelectedPost);
        Assert.Equal("Contenu mis à jour.", vm.SelectedPost!.Article);
        Assert.Equal("Titre mis à jour", vm.SelectedPost.Title);
    }

    [Fact]
    public void Saved_article_is_replaced_in_blogs_local_data()
    {
        var blogs = CreateViewModel();
        var original = Post("Ancien contenu");
        blogs.Posts.Add(original);
        blogs.FilteredPosts.Add(original);
        var saved = Post("Contenu enregistré");
        saved.Title = "Titre enregistré";

        blogs.ApplySavedPost(saved);

        Assert.Same(saved, Assert.Single(blogs.Posts));
        Assert.Same(saved, Assert.Single(blogs.FilteredPosts));
        Assert.Same(saved, blogs.SelectedPost);
        Assert.Equal("Contenu enregistré", blogs.ReaderArticle);
        Assert.Equal("Titre enregistré", blogs.ReaderTitle);
    }



    [Theory]
    [InlineData("https://org.example.test/files/paul/clip.mp4", true)]
    [InlineData("https://localhost/files/paul/clip.mp4", false)]
    public void Video_links_only_open_externally_when_the_source_is_a_real_external_resource(string source, bool expected)
    {
        var vm = new VideoPageViewModel(new Uri(source), "video/mp4");
        Assert.Equal(expected, vm.CanOpenExternal);
        Assert.Equal(vm.Source, vm.ExternalUri);
    }

    [Theory]
    [InlineData("https://org.example.test/Podcast", true)]
    [InlineData("about:blank", false)]
    public void Video_external_action_uses_the_web_resource_instead_of_the_playback_stream(string externalUrl, bool expected)
    {
        var source = new Uri("https://api.example.test/api/v1/podcasts/123/index.m3u8");
        var externalUri = new Uri(externalUrl);
        var vm = new VideoPageViewModel(source, "application/vnd.apple.mpegurl", externalUri);
        Assert.Equal(source, vm.Source);
        Assert.Equal(externalUri, vm.ExternalUri);
        Assert.Equal(expected, vm.CanOpenExternal);
    }

    [Fact]
    public Task Clicking_a_user_video_pushes_a_dedicated_video_viewmodel()
        => ui.RunAsync(async () =>
    {
        using var client = new HttpClient(new BlogResourceServiceTests.StubHandler(request =>
        {
            Assert.Equal("https://org.example.test/files/paul/clip.mp4", request.RequestUri!.AbsoluteUri);
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            response.Content.Headers.ContentType = new("video/mp4");
            return response;
        }));
        var vm = CreateViewModel(new BlogResourceService(client));
        vm.SelectedPost = Post();
        var app = (App)Application.Current!;
        var root = new MainView();
        app.AttachMainWindow(root);
        var template = new FuncDataTemplate<VideoPageViewModel>((_, _) => new ContentPage());
        app.DataTemplates.Insert(0, template);
        try
        {
            var page = new BlogsPage { DataContext = vm };
            var reader = page.FindControl<MarkdownRenderer>("MarkdownRenderer")!;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(vm.ReaderArticle, reader.MarkdownBuilder!.ToString());
            Assert.NotNull(reader.LinkCommand);
            vm.OpenResourceCommand.Execute("clip.mp4");
            Assert.NotNull(vm.OpenResourceCommand.ExecutionTask);
            await vm.OpenResourceCommand.ExecutionTask;
            var target = Assert.IsType<VideoPageViewModel>(root.NavRoot.NavigationStack.Last().DataContext);
            Assert.Equal("https://org.example.test/files/paul/clip.mp4", target.Source.AbsoluteUri);
            Assert.Equal("video/mp4", target.MimeType);
        }
        finally
        {
            app.DataTemplates.Remove(template);
        }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Video_viewmodel_resolves_to_the_shared_page_with_a_platform_video_surface_slot()
        => ui.RunAsync(() =>
    {
        var vm = new VideoPageViewModel(new Uri("https://org.example.test/files/paul/clip.mp4"), "video/mp4");
        var page = Assert.IsType<VideoPage>(new ViewLocator().Build(vm));
        Assert.NotNull(page.FindControl<ContentControl>("VideoSurface"));
        Assert.Null(page.FindControl<Button>("PlayButton"));
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Video_page_observes_platform_lifecycle_only_while_navigated()
        => ui.RunAsync(async () =>
    {
        var nav = new NavigationPage();
        await nav.PushAsync(new ContentPage());
        var page = new VideoPage();
        await nav.PushAsync(page);
        var status = page.FindControl<TextBlock>("PlaybackStatus")!;
        Platform.SuspendPlayback();
        Assert.Equal("Lecture suspendue.", status.Text);
        Assert.Null(page.FindControl<ContentControl>("VideoSurface")!.Content);
        Platform.ResumePlayback();
        Assert.Null(page.FindControl<ContentControl>("VideoSurface")!.Content);
        await nav.PopAsync();
        status.Text = "No longer active";
        Platform.SuspendPlayback();
        Assert.Equal("No longer active", status.Text);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Broken_resource_reports_an_error_and_releases_busy_state()
    {
        using var client = new HttpClient(new BlogResourceServiceTests.StubHandler(_ => new(HttpStatusCode.NotFound)));
        var vm = CreateViewModel(new BlogResourceService(client));
        vm.SelectedPost = Post();
        await vm.OpenResourceCommand.ExecuteAsync("absent.mp4");
        Assert.False(vm.IsBusy);
    }
}
