#nullable enable annotations
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using Yavsc.Blogspot;

namespace Yavsc.Models.Blog
{
  public class UploadedFile
  {
     /// <summary>
    /// File Identifier
    /// </summary>
    /// <value></value>
    [Key(), DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    [Display(Name = "Identifiant du fichier")]
    public long Id { get; set; }

    /// <summary>
    /// relative path to the file, relative to the poster space prefix
    /// </summary>
    /// <value></value>
    public string Path { get; set; }

    /// <summary>
    /// Length
    /// </summary> <summary>
    /// 
    /// </summary>
    /// <value></value>
    public long Length { get; set; }

    /// <summary>
    /// File Content type
    /// </summary>
    /// <value></value>
    public string ContentType { get; set; }

    /// <summary>
    /// Propriétaire du fichier dans l'espace de stockage personnel.
    /// Renseigné pour les fichiers téléversés via <c>api/v1/fs</c>
    /// (référencés par <see cref="EstimateAttachedFile"/> /
    /// <see cref="QueryAttachedFile"/>). Reste <c>null</c> pour les
    /// pièces jointes de blog historiques (<see cref="BlogAttachedFile"/>),
    /// qui ne sont pas adressées par propriétaire.
    /// </summary>
    public string? OwnerId { get; set; }

    [ForeignKey("OwnerId")]
    public virtual ApplicationUser? Owner { get; set; }
  }

  [PrimaryKey(nameof(FileId), nameof(PostId))]
  public class BlogAttachedFile
  {
    /// <summary>
    /// File Id (part of composite key)
    /// </summary>
    /// <value></value>
    public long FileId { get; set; }

    [ForeignKey("FileId")]
    public virtual UploadedFile File { get; set; }

    /// <summary>
    /// Post Id (part of composite key)
    /// </summary>
    /// <value></value>
    public long PostId { get; set; }

    [ForeignKey("PostId")]
    public virtual BlogPost Post { get; set; }

    public BlogAttachmentDto ToPayload(BlogPost? post = null)
    {
      post ??= Post;
      var owner = post.Author?.UserName ?? string.Empty;
      var relativePath = string.Join('/', new[] { owner, "blogs", post.Id.ToString(), File.Path });
      var url = string.Join('/', new[]
      {
        Constants.UserFilesPath.TrimEnd('/'),
        Uri.EscapeDataString(owner),
        "blogs",
        post.Id.ToString(),
        Uri.EscapeDataString(File.Path)
      });

      return new BlogAttachmentDto
      {
        FileId = FileId,
        Path = relativePath,
        Url = url,
        Size = File.Length,
        ContentType = File.ContentType
      };
    }
  }
}
