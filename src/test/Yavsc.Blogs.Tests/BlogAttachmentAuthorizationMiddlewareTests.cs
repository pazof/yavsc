using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Yavsc.Models;
using Yavsc.Models.Access;
using Yavsc.Models.Blog;
using Yavsc.Models.Relationship;
using Yavsc.Services;
using Yavsc.ViewModels.Auth;

namespace Yavsc.Blogs.Tests;

[Trait("Category", "non-reg")]
public sealed class BlogAttachmentAuthorizationMiddlewareTests
{
    [Fact]
    public async Task Private_attachment_is_rejected_for_anonymous_reader()
    {
        await using var db = CreateDb();
        SeedAttachment(db, out var post);

        var (status, nextCalled) = await InvokeAsync(db, Anonymous(), post.Id);

        Assert.Equal(StatusCodes.Status401Unauthorized, status);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task Private_attachment_is_available_to_its_post_author()
    {
        await using var db = CreateDb();
        SeedAttachment(db, out var post);

        var (status, nextCalled) = await InvokeAsync(db, Principal("alice"), post.Id);

        Assert.Equal(StatusCodes.Status204NoContent, status);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task Private_attachment_is_available_to_a_member_of_an_authorized_circle()
    {
        await using var db = CreateDb();
        SeedAttachment(db, out var post);
        var circle = new Circle { OwnerId = "alice", Name = "Readers" };
        db.Circle.Add(circle);
        db.SaveChanges();
        db.CircleMembers.Add(new CircleMember { CircleId = circle.Id, MemberId = "bob" });
        db.CircleAuthorizationToBlogPost.Add(new CircleAuthorizationToBlogPost
        {
            CircleId = circle.Id,
            BlogPostId = post.Id
        });
        db.SaveChanges();

        var (status, nextCalled) = await InvokeAsync(db, Principal("bob"), post.Id);

        Assert.Equal(StatusCodes.Status204NoContent, status);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task Attachment_of_published_post_is_available_to_anonymous_reader()
    {
        await using var db = CreateDb();
        SeedAttachment(db, out var post);
        db.blogSpotPublications.Add(new BlogSpotPublication { PostId = post.Id });
        db.SaveChanges();

        var (status, nextCalled) = await InvokeAsync(db, Anonymous(), post.Id);

        Assert.Equal(StatusCodes.Status204NoContent, status);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task Unknown_blog_attachment_path_is_not_served()
    {
        await using var db = CreateDb();
        SeedAttachment(db, out _);

        var (status, nextCalled) = await InvokeAsync(
            db,
            Principal("alice"),
            1,
            "missing.txt");

        Assert.Equal(StatusCodes.Status404NotFound, status);
        Assert.False(nextCalled);
    }

    private static ApplicationDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var db = new ApplicationDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private static void SeedAttachment(ApplicationDbContext db, out BlogPost post)
    {
        var author = new ApplicationUser
        {
            Id = "alice",
            UserName = "alice",
            Email = "alice@example.test"
        };
        post = new BlogPost
        {
            AuthorId = author.Id,
            Author = author,
            Title = "Private post",
            Article = "Private body"
        };
        var file = new UploadedFile
        {
            Path = "notes.txt",
            Length = 12,
            ContentType = "text/plain",
            OwnerId = author.Id
        };
        db.BlogSpot.Add(post);
        db.UploadedFiles.Add(file);
        db.SaveChanges();
        db.BlogAttachedFiles.Add(new BlogAttachedFile
        {
            PostId = post.Id,
            FileId = file.Id,
            Post = post,
            File = file
        });
        db.SaveChanges();
    }

    private static ClaimsPrincipal Anonymous() => new(new ClaimsIdentity());

    private static ClaimsPrincipal Principal(string userId)
        => new(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId)],
            "test"));

    private static async Task<(int Status, bool NextCalled)> InvokeAsync(
        ApplicationDbContext db,
        ClaimsPrincipal user,
        long postId,
        string fileName = "notes.txt")
    {
        var nextCalled = false;
        var middleware = new BlogAttachmentAuthorizationMiddleware(_ =>
        {
            nextCalled = true;
            _.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        });
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = $"{Constants.UserFilesPath}/alice/blogs/{postId}/{fileName}";
        context.User = user;

        var authorizationService = new PermissionHandlerAuthorizationService(
            new PermissionHandler(db));
        await middleware.InvokeAsync(context, db, authorizationService);

        return (context.Response.StatusCode, nextCalled);
    }

    private sealed class PermissionHandlerAuthorizationService(
        PermissionHandler handler) : IAuthorizationService
    {
        public Task<AuthorizationResult> AuthorizeAsync(
            ClaimsPrincipal user,
            object? resource,
            IEnumerable<IAuthorizationRequirement> requirements)
        {
            var context = new AuthorizationHandlerContext(
                requirements,
                user,
                resource);
            handler.HandleAsync(context);
            return Task.FromResult(context.HasSucceeded
                ? AuthorizationResult.Success()
                : AuthorizationResult.Failed());
        }

        public Task<AuthorizationResult> AuthorizeAsync(
            ClaimsPrincipal user,
            object? resource,
            string policyName)
            => throw new NotSupportedException();
    }
}
