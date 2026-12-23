using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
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
    public async Task Private_attachment_uses_identity_cookie_when_bearer_did_not_authenticate()
    {
        await using var db = CreateDb();
        SeedAttachment(db, out var post);
        var nextCalled = false;
        var middleware = new BlogAttachmentAuthorizationMiddleware(_ =>
        {
            nextCalled = true;
            _.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        });
        await using var services = new ServiceCollection()
            .AddSingleton<IAuthenticationService>(new CookieAuthenticationService(Principal("alice")))
            .BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = $"{Constants.UserFilesPath}/alice/blogs/{post.Id}/notes.txt";
        context.User = Anonymous();

        await middleware.InvokeAsync(context, db,
            new PermissionHandlerAuthorizationService(new PermissionHandler(db)));

        Assert.Equal(StatusCodes.Status204NoContent, context.Response.StatusCode);
        Assert.True(nextCalled);
        Assert.Equal("alice", context.User.FindFirstValue(ClaimTypes.NameIdentifier));
    }

    [Fact]
    public async Task Private_attachment_is_rejected_for_an_unauthorized_reader()
    {
        await using var db = CreateDb();
        SeedAttachment(db, out var post);

        var (status, nextCalled) = await InvokeAsync(db, Principal("charlie"), post.Id);

        Assert.Equal(StatusCodes.Status403Forbidden, status);
        Assert.False(nextCalled);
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

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public async Task Attachment_of_published_post_is_available_to_anonymous_reader(string method)
    {
        await using var db = CreateDb();
        SeedAttachment(db, out var post);
        db.blogSpotPublications.Add(new BlogSpotPublication { PostId = post.Id });
        db.SaveChanges();

        var (status, nextCalled) = await InvokeAsync(db, Anonymous(), post.Id, method: method);

        Assert.Equal(StatusCodes.Status204NoContent, status);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task Attachment_of_published_post_is_available_to_authenticated_reader()
    {
        await using var db = CreateDb();
        SeedAttachment(db, out var post);
        db.blogSpotPublications.Add(new BlogSpotPublication { PostId = post.Id });
        db.SaveChanges();

        var (status, nextCalled) = await InvokeAsync(db, Principal("bob"), post.Id);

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

    [Theory]
    [InlineData("/files/alice/blogs")]
    [InlineData("/files/alice/blogs/1")]
    [InlineData("/files/alice/blogs/not-a-post/file.txt")]
    public async Task Incomplete_blog_attachment_paths_are_not_served(string path)
    {
        await using var db = CreateDb();
        var nextCalled = false;
        var middleware = new BlogAttachmentAuthorizationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = path;

        await middleware.InvokeAsync(context, db, new PermissionHandlerAuthorizationService(new PermissionHandler(db)));

        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task Authorized_attachment_response_is_not_cacheable()
    {
        await using var db = CreateDb();
        SeedAttachment(db, out var post);
        var middleware = new BlogAttachmentAuthorizationMiddleware(_ => Task.CompletedTask);
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = $"{Constants.UserFilesPath}/alice/blogs/{post.Id}/notes.txt";
        context.User = Principal("alice");

        await middleware.InvokeAsync(context, db, new PermissionHandlerAuthorizationService(new PermissionHandler(db)));

        Assert.Equal("private, no-store", context.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task File_server_serves_a_published_attachment_anonymously()
    {
        await using var db = CreateDb();
        SeedAttachment(db, out var post);
        db.blogSpotPublications.Add(new BlogSpotPublication { PostId = post.Id });
        db.SaveChanges();
        var root = Path.Combine(Path.GetTempPath(), $"yavsc-attachment-{Guid.NewGuid():N}");
        var directory = Path.Combine(root, "alice", "blogs", post.Id.ToString());
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "notes.txt"), "public content", TestContext.Current.CancellationToken);
        try
        {
            using var provider = new PhysicalFileProvider(root);
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddSingleton(db);
            builder.Services.AddSingleton<IAuthorizationService>(new PermissionHandlerAuthorizationService(new PermissionHandler(db)));
            await using var app = builder.Build();
            app.UseMiddleware<BlogAttachmentAuthorizationMiddleware>();
            app.UseFileServer(new FileServerOptions { FileProvider = provider, RequestPath = Constants.UserFilesPath });
            await app.StartAsync(TestContext.Current.CancellationToken);
            using var http = app.GetTestClient();
            var path = $"{Constants.UserFilesPath}/alice/blogs/{post.Id}/notes.txt";

            using var response = await http.GetAsync(path, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("public content", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            Assert.False(response.Headers.CacheControl?.NoStore == true);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task File_server_streams_a_personal_video_by_path_and_range_without_a_file_row()
    {
        await using var db = CreateDb();
        var root = Path.Combine(Path.GetTempPath(), $"yavsc-personal-video-{Guid.NewGuid():N}");
        var directory = Path.Combine(root, "alice", "captures");
        Directory.CreateDirectory(directory);
        var bytes = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        await File.WriteAllBytesAsync(
            Path.Combine(directory, "cut final.mp4"),
            bytes,
            TestContext.Current.CancellationToken);
        try
        {
            using var provider = new PhysicalFileProvider(root);
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddSingleton(db);
            builder.Services.AddSingleton<IAuthorizationService>(
                new PermissionHandlerAuthorizationService(new PermissionHandler(db)));
            await using var app = builder.Build();
            app.UseMiddleware<BlogAttachmentAuthorizationMiddleware>();
            app.UseFileServer(new FileServerOptions
            {
                FileProvider = provider,
                RequestPath = Constants.UserFilesPath
            });
            await app.StartAsync(TestContext.Current.CancellationToken);
            using var http = app.GetTestClient();
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"{Constants.UserFilesPath}/alice/captures/cut%20final.mp4");
            request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(5, 11);

            using var response = await http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
            Assert.Equal(bytes[5..12],
                await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
            Assert.Empty(db.UploadedFiles);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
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
        string fileName = "notes.txt",
        string method = "GET")
    {
        var nextCalled = false;
        var middleware = new BlogAttachmentAuthorizationMiddleware(_ =>
        {
            nextCalled = true;
            _.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        });
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = $"{Constants.UserFilesPath}/alice/blogs/{postId}/{fileName}";
        context.User = user;

        var authorizationService = new PermissionHandlerAuthorizationService(
            new PermissionHandler(db));
        await middleware.InvokeAsync(context, db, authorizationService);

        return (context.Response.StatusCode, nextCalled);
    }

    private sealed class CookieAuthenticationService(ClaimsPrincipal principal) : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
            => Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, scheme!)));

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
            => Task.CompletedTask;

        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
            => Task.CompletedTask;

        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
            => Task.CompletedTask;

        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
            => Task.CompletedTask;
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
