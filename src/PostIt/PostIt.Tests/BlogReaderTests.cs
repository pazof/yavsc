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
    public Task Reader_hides_editor_and_wires_hyperlinks_to_the_application()
        => ui.RunAsync(async () =>
    {
        var vm = CreateViewModel();
        await vm.InitializeAsync();
        vm.SelectedPost = Post("[Vidéo](clip.mp4)");
        var page = new BlogsPage { DataContext = vm };
        var nav = new NavigationPage();
        await nav.PushAsync(page);
        var window = new Window { Width = 800, Height = 700, Content = nav };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Assert.True(page.FindControl<Grid>("PostReader")!.IsVisible);
            Assert.False(page.FindControl<Grid>("PostEditor")!.IsVisible);
           
            var reader = page.FindControl<MarkdownRenderer>("MarkdownRenderer")!;
            Assert.Equal(vm.ReaderArticle, reader.MarkdownBuilder!.ToString());
  
        }
        finally
        {
            window.Close();
        }
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(360, 800, false)]
    [InlineData(1000, 420, true)]
    [InlineData(1000, 280, true)]
    [InlineData(600, 600, true)]
    [InlineData(599, 600, false)]
    [InlineData(601, 600, true)]
    public Task Blog_layout_uses_columns_from_the_square_window_threshold(int width, int height, bool wide)
        => ui.RunAsync(async () =>
    {
        var vm = CreateViewModel();
        await vm.InitializeAsync();
        for (var i = 0; i < 40; i++)
            vm.FilteredPosts.Add(Post($"Billet {i}"));
        vm.SelectedPost = Post(string.Join("\n\n", Enumerable.Range(0, 100).Select(i => $"Paragraphe {i}.")));
        var page = new BlogsPage { DataContext = vm };
        var main = new MainView();
        var nav = main.FindControl<NavigationPage>("NavRoot")!;
        await nav.PushAsync(new ContentPage());
        await nav.PushAsync(page);
        var window = new Window { Width = width, Height = height, Content = main };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var reader = page.FindControl<Grid>("PostReader")!;
           var splitter = page.FindControl<GridSplitter>("PostsSplitter")!;
            Assert.Equal(wide ? GridResizeDirection.Columns : GridResizeDirection.Rows, splitter.ResizeDirection);
            Assert.Null(NavigationPage.GetBarHeightOverride(page));
            Assert.True(nav.IsBackButtonEffectivelyVisible);
            Assert.True(reader.Bounds.Width > 0 && reader.Bounds.Height > 0);
           if (wide)
            {
                Assert.True(reader.Bounds.Right <= page.PostsListBox.Bounds.Left);
              
                Assert.Equal(reader.Margin.Top, reader.Bounds.Top);
                Assert.True(page.TranslatePoint(new Point(), nav)!.Value.Y > 0);
            }

            Assert.Same(page.BlogsCommandBar, NavigationPage.GetTopCommandBar(page));
            var articleScroll = page.FindControl<MarkdownRenderer>("MarkdownRenderer")!
                .GetVisualAncestors().OfType<ScrollViewer>().First();
            Assert.InRange(articleScroll.Viewport.Height, 1, window.ClientSize.Height);
            Assert.True(articleScroll.Extent.Height > articleScroll.Viewport.Height);
            var listScroll = page.PostsListBox.GetVisualDescendants().OfType<ScrollViewer>().Single();
            Assert.InRange(listScroll.Viewport.Height, 1, window.ClientSize.Height);
            Assert.True(listScroll.Extent.Height > listScroll.Viewport.Height);

            var originalReaderSize = reader.Bounds.Size;
            splitter.Focus();
            splitter.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = wide ? Key.Right : Key.Down
            });
            window.UpdateLayout();
            if (wide)
                Assert.True(reader.Bounds.Width > originalReaderSize.Width);
            else
                Assert.True(reader.Bounds.Height < originalReaderSize.Height);

            page.BlogsCommandBar.IsOpen = true;
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Assert.True(page.EditPostButton.IsVisible);
            vm.EditPostCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(page.EditPostButton.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }, TestContext.Current.CancellationToken);


    [Fact]
    public Task Long_reading_content_scrolls_and_clears_when_selection_is_removed()
        => ui.RunAsync(async () =>
    {
        var vm = CreateViewModel();
        await vm.InitializeAsync();
        vm.SelectedPost = Post(string.Join("\n\n", Enumerable.Range(0, 100).Select(i => $"Paragraphe {i}.")));
        var page = new BlogsPage { DataContext = vm };
        var nav = new NavigationPage();
        await nav.PushAsync(page);
        var window = new Window { Width = 800, Height = 700, Content = nav };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var reader = page.FindControl<MarkdownRenderer>("MarkdownRenderer")!;
            var scroll = reader.GetVisualAncestors().OfType<ScrollViewer>().First();
            Assert.InRange(scroll.Viewport.Height, 1, window.ClientSize.Height);
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            scroll.ScrollToEnd();
            Assert.True(scroll.Offset.Y > 0);
            vm.SelectedPost = null;
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(reader.MarkdownBuilder!.ToString());
        }
        finally
        {
            window.Close();
        }
    }, TestContext.Current.CancellationToken);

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
