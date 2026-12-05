#nullable enable

namespace Yavsc.Blogspot;

/// <summary>
/// A reference to a file attached to a blog post.
/// </summary>
public sealed class BlogAttachmentDto
{
    public long FileId { get; set; }

    /// <summary>
    /// Path relative to the user-files root.
    /// </summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>
    /// Download URL relative to the application origin.
    /// </summary>
    public string Url { get; set; } = string.Empty;

    public long Size { get; set; }

    public string ContentType { get; set; } = string.Empty;
}
