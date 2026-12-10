using System.Security.Claims;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Yavsc.Models;
using Yavsc.Models.Access;
using Yavsc.Models.Blog;
using Yavsc.Models.Relationship;
using Yavsc.Services;
using Xunit;

namespace Yavsc.Org.Tests.Services;

[Trait("Category", "non-reg")]
public class FileSystemAuthManagerTests
{
    [Fact]
    public void SetAccess_creates_acl_row_with_owner_path_and_flags()
    {
        using var scope = CreateScope();
        scope.Service.SetAccess(scope.Circle.Id, "alice/documents/report.txt", FileAccessRight.Read | FileAccessRight.Write);

        var row = scope.Db.CircleAuthorizationToFile.Single();

        Assert.Equal(scope.Circle.Id, row.CircleId);
        Assert.Equal("alice/documents/report.txt", row.Path);
        Assert.Equal("alice", row.OwnerId);
        Assert.Equal(FileAccessRight.Read | FileAccessRight.Write, row.Access);
    }

    [Fact]
    public void File_access_uses_circle_authorization_to_file()
    {
        using var scope = CreateScope();
        var reader = new ApplicationUser { Id = "bob", UserName = "bob", Email = "bob@example.test" };
        scope.Db.Users.Add(reader);
        scope.Db.CircleMembers.Add(new CircleMember { CircleId = scope.Circle.Id, MemberId = reader.Id });
        scope.Db.SaveChanges();
        scope.Service.SetAccess(scope.Circle.Id, "alice/documents/report.txt", FileAccessRight.Read);

        Assert.Equal(FileAccessRight.Read,
            scope.Service.GetFilePathAccess(Principal(reader.Id), "alice/documents/report.txt"));
        Assert.Equal(FileAccessRight.None,
            scope.Service.GetFilePathAccess(Principal("charlie"), "alice/documents/report.txt"));
    }

    [Fact]
    public void SetAccess_updates_existing_acl_row_without_duplicates()
    {
        using var scope = CreateScope();

        scope.Service.SetAccess(scope.Circle.Id, "alice/documents/report.txt", FileAccessRight.Read);
        scope.Service.SetAccess(scope.Circle.Id, "alice/documents/report.txt", FileAccessRight.Write);

        var rows = scope.Db.CircleAuthorizationToFile.ToList();

        Assert.Single(rows);
        Assert.Equal(FileAccessRight.Write, rows[0].Access);
    }

    [Fact]
    public void Blog_attachment_access_is_inherited_from_its_published_post_for_anonymous_reader()
    {
        using var scope = CreateScope();
        var post = scope.AddBlogAttachment();
        scope.Db.blogSpotPublications.Add(new BlogSpotPublication { PostId = post.Id });
        scope.Db.SaveChanges();

        var access = scope.Service.GetFilePathAccess(
            new ClaimsPrincipal(new ClaimsIdentity()),
            $"alice/blogs/{post.Id}/photo.jpg");

        Assert.Equal(FileAccessRight.Read, access);
    }

    [Fact]
    public void SetAccess_does_not_create_file_acl_for_blog_attachment_path()
    {
        using var scope = CreateScope();

        scope.Service.SetAccess(scope.Circle.Id, "alice/blogs/42/photo.jpg", FileAccessRight.Read);

        Assert.Empty(scope.Db.CircleAuthorizationToFile);
    }

    [Fact]
    public void Private_blog_attachment_access_ignores_file_acl_and_uses_blog_circle_acl()
    {
        using var scope = CreateScope();
        var post = scope.AddBlogAttachment();
        var reader = new ApplicationUser { Id = "bob", UserName = "bob", Email = "bob@example.test" };
        scope.Db.Users.Add(reader);
        scope.Db.CircleMembers.Add(new CircleMember { CircleId = scope.Circle.Id, MemberId = reader.Id });
        scope.Db.CircleAuthorizationToFile.Add(new CircleAuthorizationToFile
        {
            CircleId = scope.Circle.Id,
            OwnerId = "alice",
            Path = $"alice/blogs/{post.Id}/photo.jpg",
            Access = FileAccessRight.Read | FileAccessRight.Write
        });
        scope.Db.SaveChanges();

        Assert.Equal(FileAccessRight.None, scope.Service.GetFilePathAccess(Principal(reader.Id),
            $"alice/blogs/{post.Id}/photo.jpg"));

        scope.Db.CircleAuthorizationToBlogPost.Add(new CircleAuthorizationToBlogPost
        {
            CircleId = scope.Circle.Id,
            BlogPostId = post.Id
        });
        scope.Db.SaveChanges();

        Assert.Equal(FileAccessRight.Read, scope.Service.GetFilePathAccess(Principal(reader.Id),
            $"alice/blogs/{post.Id}/photo.jpg"));
    }

    [Fact]
    public void Blog_attachment_owner_has_read_write_without_a_file_acl()
    {
        using var scope = CreateScope();
        var post = scope.AddBlogAttachment();

        Assert.Equal(FileAccessRight.Read | FileAccessRight.Write,
            scope.Service.GetFilePathAccess(Principal("alice"), $"alice/blogs/{post.Id}/photo.jpg"));
    }

    [Fact]
    public void SetAccess_none_removes_existing_acl_row()
    {
        using var scope = CreateScope();

        scope.Service.SetAccess(scope.Circle.Id, "alice/documents/report.txt", FileAccessRight.Read);
        scope.Service.SetAccess(scope.Circle.Id, "alice/documents/report.txt", FileAccessRight.None);

        Assert.Empty(scope.Db.CircleAuthorizationToFile);
    }

    [Fact]
    public void SetAccess_ignores_unknown_owner_prefix()
    {
        using var scope = CreateScope();

        scope.Service.SetAccess(scope.Circle.Id, "unknown/documents/report.txt", FileAccessRight.Read);

        Assert.Empty(scope.Db.CircleAuthorizationToFile);
    }

    [Fact]
    public void Deleting_circle_cascades_file_acl_rows()
    {
        using var scope = CreateScope();

        scope.Service.SetAccess(scope.Circle.Id, "alice/documents/report.txt", FileAccessRight.Read);
        scope.Db.Circle.Remove(scope.Circle);
        scope.Db.SaveChanges();

        Assert.Empty(scope.Db.CircleAuthorizationToFile);
    }

    private static TestScope CreateScope()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ApplicationDbContext(options);
        db.Database.EnsureCreated();

        db.Users.Add(new ApplicationUser
        {
            Id = "alice",
            UserName = "alice",
            Email = "alice@example.test"
        });
        db.SaveChanges();

        var circle = new Circle
        {
            OwnerId = "alice",
            Name = "shared",
            Public = false
        };

        db.Circle.Add(circle);
        db.SaveChanges();

        var service = new FileSystemAuthManager(db, Options.Create(new SiteSettings()));
        return new TestScope(connection, db, service, circle);
    }

    private static ClaimsPrincipal Principal(string userId) => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, userId)], "test"));

    private sealed class TestScope : IDisposable
    {
        public TestScope(SqliteConnection connection, ApplicationDbContext db, FileSystemAuthManager service, Circle circle)
        {
            Connection = connection;
            Db = db;
            Service = service;
            Circle = circle;
        }

        public SqliteConnection Connection { get; }
        public ApplicationDbContext Db { get; }
        public FileSystemAuthManager Service { get; }
        public Circle Circle { get; }

        public BlogPost AddBlogAttachment()
        {
            var post = new BlogPost
            {
                AuthorId = "alice",
                Title = "Private post",
                Article = "body"
            };
            var file = new UploadedFile
            {
                OwnerId = "alice",
                Path = "photo.jpg",
                ContentType = "image/jpeg",
                Length = 12
            };
            Db.BlogSpot.Add(post);
            Db.UploadedFiles.Add(file);
            Db.SaveChanges();
            Db.BlogAttachedFiles.Add(new BlogAttachedFile { PostId = post.Id, FileId = file.Id });
            Db.SaveChanges();
            return post;
        }

        public void Dispose()
        {
            Db.Dispose();
            Connection.Dispose();
        }
    }
}
