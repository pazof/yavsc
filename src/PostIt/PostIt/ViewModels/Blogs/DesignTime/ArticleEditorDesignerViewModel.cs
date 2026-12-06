using Yavsc.Blogspot;

namespace PostIt.ViewModels.Blogs.DesignTime;

public class ArticleEditorDesignerViewModel : ArticleEditorViewModel
{
    public ArticleEditorDesignerViewModel()
    {
        DraftTitle = "Billet de démonstration";
        DraftArticle = "# Markdown\n\nContenu de démonstration.";
    }

    public ArticleEditorDesignerViewModel(BlogPostDto post)
        : base(null, new Settings(), post)
    {
    }
}