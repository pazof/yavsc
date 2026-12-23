using System;
using System.Collections.Generic;

namespace Yavsc.Api.Client;

/// <summary>
/// Représentation d'un répertoire de l'espace de stockage personnel,
/// renvoyée par <c>GET api/v1/fs/{subdir}</c> (host Blogs). Ne dépend pas
/// des helpers serveur : c'est un pur DTO de désérialisation.
/// </summary>
public sealed class UserDirectoryDto
{
    public string? UserName { get; set; }
    public string? SubPath { get; set; }
    public FileEntryDto[] Files { get; set; } = Array.Empty<FileEntryDto>();
    public DirEntryDto[] SubDirectories { get; set; } = Array.Empty<DirEntryDto>();
}

public sealed class FileEntryDto
{
    public string? Name { get; set; }
    public long Size { get; set; }
    public DateTime LastModified { get; set; }

    public bool IsVideo =>
        VideoExtensions.Contains(System.IO.Path.GetExtension(Name ?? string.Empty));

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".3g2", ".3gp", ".asf", ".avi", ".f4v", ".flv", ".m2ts", ".m4v", ".mkv", ".mov", ".mp4",
        ".mpeg", ".mpg", ".mts", ".mxf", ".ogv", ".ts", ".vob", ".webm", ".wmv"
    };
}

public sealed class DirEntryDto
{
    public string? Name { get; set; }
}

/// <summary>
/// Métadonnées d'une pièce jointe (fichier de l'espace perso rattaché à
/// un devis ou une demande), renvoyées par les endpoints d'attachement.
/// </summary>
public sealed class AttachmentDto
{
    /// <summary>Chemin relatif dans l'espace perso du propriétaire.</summary>
    public string? Path { get; set; }
    public long Size { get; set; }
    public string? ContentType { get; set; }
    public string? OwnerId { get; set; }
    public string? OwnerName { get; set; }
}

/// <summary>
/// Métadonnées d'un fichier reçu après un téléversement multipart vers
/// <c>POST api/v1/fs/{subdir}</c>.
/// </summary>
public sealed class FileReceivedDto
{
    public string? FileName { get; set; }
    public long Length { get; set; }
    public string? ContentType { get; set; }
    public bool QuotaOffense { get; set; }
    public bool Overridden { get; set; }
}

/// <summary>
/// Contenu d'un fichier à téléverser (nom, octets, type MIME), à l'image
/// de <see cref="BlogUploadFile"/> mais pour l'espace perso générique.
/// </summary>
public sealed record UploadFile(string FileName, byte[] Content, string? ContentType);