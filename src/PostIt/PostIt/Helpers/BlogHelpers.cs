using PostIt.Services;
using PostIt.ViewModels;
using PostIt.ViewModels.Blogs;
using Yavsc.Api.Client;
using Yavsc.Blogspot;

namespace PostIt.Helpers;
public static class BlogHelpers
{
    public static ArticleEditorViewModel CreateEditor(
        this BlogPostDto post,
        BlogApiClient? blogClient,
        Settings settings)
        => new(blogClient, settings, post);
}