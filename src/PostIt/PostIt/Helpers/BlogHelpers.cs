using PostIt.ViewModels.Blogs;
using PostIt.ViewModels.Blogs.DesignTime;
using Yavsc.Blogspot;

namespace PostIt.Helpers;
public static class BlogHelpers
{
    public static ArticleEditorViewModel CreateEditor(this BlogPostDto post)
        => new ArticleEditorDesignerViewModel(post);
}