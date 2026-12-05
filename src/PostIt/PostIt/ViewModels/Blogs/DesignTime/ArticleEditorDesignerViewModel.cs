using Yavsc.Blogspot;

namespace PostIt.ViewModels.Blogs.DesignTime;

public class ArticleEditorDesignerViewModel : ArticleEditorViewModel
{

    public ArticleEditorDesignerViewModel(BlogPostDto post)
    {
        this.DraftTitle = post.Title;
        this.DraftArticle = post.Article;
        this.DraftIsPublished = post.IsPublished;
      //  this.DraftAttachments = post.Attachments;
    }
}