using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Yavsc.Models;
using Yavsc.ViewModels.Auth;

namespace Yavsc.Services;

/// <summary>
/// Applies the owning blog post's read permission to files stored below a
/// blog attachment directory before the static file server can serve them.
/// </summary>
public sealed class BlogAttachmentAuthorizationMiddleware
{
    private readonly RequestDelegate _next;

    public BlogAttachmentAuthorizationMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        ApplicationDbContext dbContext,
        IAuthorizationService authorizationService)
    {
        if (!HttpMethods.IsGet(context.Request.Method)
            && !HttpMethods.IsHead(context.Request.Method))
        {
            await _next(context);
            return;
        }

        if (!context.Request.Path.StartsWithSegments(
                Constants.UserFilesPath,
                out var relativePath)
            || !TryParseAttachmentPath(relativePath, out var owner, out var postId, out var filePath))
        {
            await _next(context);
            return;
        }

        var post = await dbContext.BlogAttachedFiles
            .Where(a => a.PostId == postId
                && a.Post.Author.UserName == owner
                && a.File.Path == filePath)
            .Select(a => a.Post)
            .FirstOrDefaultAsync(context.RequestAborted);

        if (post is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var result = await authorizationService.AuthorizeAsync(
            context.User,
            post,
            new ReadPermission());
        if (!result.Succeeded)
        {
            context.Response.StatusCode = context.User.Identity?.IsAuthenticated == true
                ? StatusCodes.Status403Forbidden
                : StatusCodes.Status401Unauthorized;
            return;
        }

        await _next(context);
    }

    private static bool TryParseAttachmentPath(
        PathString relativePath,
        out string owner,
        out long postId,
        out string filePath)
    {
        owner = string.Empty;
        postId = 0;
        filePath = string.Empty;

        var segments = relativePath.Value?
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments is null
            || segments.Length < 4
            || !string.Equals(segments[1], "blogs", StringComparison.OrdinalIgnoreCase)
            || !long.TryParse(segments[2], out postId))
        {
            return false;
        }

        owner = Uri.UnescapeDataString(segments[0]);
        filePath = Uri.UnescapeDataString(string.Join('/', segments.Skip(3)));
        return true;
    }
}
