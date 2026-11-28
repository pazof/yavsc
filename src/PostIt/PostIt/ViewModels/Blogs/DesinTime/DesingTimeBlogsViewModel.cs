using System;
using LibVLCSharp.Shared;
using PostIt.ViewModels;
using Yavsc.Blogspot;

namespace Yavsc.ViewModels.Blogs.DesinTime;

public class DesingTimeBlogsViewModel : BlogsViewModelBase
{
    public DesingTimeBlogsViewModel()
    {
        WindowTitle="Design Time Blogs";
        DraftTitle = "Sample Draft Title";
        DraftArticle = "Sample Draft Article";
        DraftIsPublished = false;
        IsDraftModified = false;
        SelectedPost = new BlogPostDto
        {
            Title = "Sample Selected Post Title",
            Article = "Sample Selected Post Article",
            Author = new BlogPostAuthorDto { UserName = "Sample Author" },
            DateModified = DateTime.Now
        };
    }
}
