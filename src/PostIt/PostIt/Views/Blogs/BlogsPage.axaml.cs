using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using LiveMarkdown.Avalonia;
using Markdig.Syntax.Inlines;
using Microsoft.Extensions.DependencyInjection;
using PostIt.Services;
using PostIt.ViewModels.Blogs;

namespace PostIt.Views.Blogs;

public partial class BlogsPage : ContentPage
{
    private bool? _isWideLayout;
    private bool? _isCompactEditor;

    public BlogsPage() : this(() =>
        (Application.Current as App)?.ServiceProvider?.GetService<YavscApiClient>())
    {
    }

    internal BlogsPage(Func<YavscApiClient?> getClient)
    {
        InitializeComponent();
        MarkdownRenderer.LinkCommand = new RelayCommand<LinkClickedEventArgs>(args =>
        {
            if (DataContext is BlogsViewModel vm && args?.HRef is { } uri)
                vm.OpenResourceCommand.Execute(uri.AbsoluteUri);
        });
        var imageLoader = new BlogMarkdownImageLoader(getClient);
        ConfigureImageLoader(ReaderPhotoImage, imageLoader);
        MarkdownRenderer.NodeHooks.Register<LinkInlineNode>(beforeUpdate: context =>
        {
            if (context.MarkdownObject is not LinkInline { IsImage: true }
                || context.Node.Inline is not Link link || link.Image is not null)
                return;

            var image = new Image { Classes = { "Link" } };
            ConfigureImageLoader(image, imageLoader);
            link.Image = image;
        });
        AddHandler(InputElement.GotFocusEvent, (_, _) => QueueLayoutUpdate(), RoutingStrategies.Bubble);
        AddHandler(InputElement.LostFocusEvent, (_, _) => QueueLayoutUpdate(), RoutingStrategies.Bubble);
        SizeChanged += (_, _) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            UpdateResponsiveLayout();
        });
    }

    private static void ConfigureImageLoader(Image image, AsyncImageLoaderHandler imageLoader)
    {
        AsyncImageLoader.SetCache(image, UncachedMarkdownImages.Shared);
        AsyncImageLoader.SetHandlers(image,
        [
            imageLoader,
            LocalFileAsyncImageLoaderHandler.Shared,
            AvaloniaResourceAsyncImageLoaderHandler.Shared,
            DataUrlAsyncImageLoaderHandler.Shared,
            RawAsyncImageLoaderHandler.Shared
        ]);
    }

    private void QueueLayoutUpdate()
        => Avalonia.Threading.Dispatcher.UIThread.Post(UpdateResponsiveLayout);

    private void UpdateResponsiveLayout()
    {
        var size = TopLevel.GetTopLevel(this)?.ClientSize ?? Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0)
            return;

        // Use the window size so compacting the navigation bar cannot change the orientation.
        var isWide = size.Width >= size.Height;
        var compact = this.FindAncestorOfType<MainView>()?.IsSoftKeyboardOpen == true
            ;
        var sideBySide = compact && isWide;
        if (_isCompactEditor != compact || _isWideLayout != isWide)
        {
            _isCompactEditor = compact;
          }
        if (_isWideLayout == isWide)
            return;
        _isWideLayout = isWide;

       }

    protected override async void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (DataContext is ViewModels.Blogs.BlogsViewModel vm)
        {
            await vm.InitializeAsync();
            
        }
    }

}
