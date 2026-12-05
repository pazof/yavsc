using System;
using Yavsc.Blogspot;

namespace PostIt.ViewModels.Blogs.DesignTime;

public class DesignTimeBlogsViewModel : BlogsViewModel
{
    public DesignTimeBlogsViewModel()
    {
        WindowTitle = "Design Time Blogs";
       
        SelectedPost = new BlogPostDto
        {
            Id=1,
            Title = "Sample Selected Post Title",
            Article = "Sample Selected Post Article",
            Author = new BlogPostAuthorDto { UserName = "Sample Author" },
            DateModified = DateTime.Now
        };
        this.Posts.Add(SelectedPost);
        this.Posts.Add(
          new BlogPostDto
          {
            Id=2,
              AuthorId="joe",
              Title="Hey",
              Article="Hey Joe ! ",
              DateModified = DateTime.Now.AddDays(-3)
          });
        this.ApplyFilter();
    }
}
