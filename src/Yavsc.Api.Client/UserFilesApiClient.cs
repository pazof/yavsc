using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Yavsc.Abstract.Files;

namespace Yavsc.Api.Client;

/// <summary>
/// Client HTTP de l'espace de stockage personnel
/// (<c>api/v1/fs</c>, servi par le host <c>Yavsc.Blogs</c>). Même forme
/// que <see cref="BlogApiClient"/> : le transport (URL de base, JSON,
/// Bearer, refresh silencieux sur 401) est délégué à
/// <see cref="IYavscApiClient"/> ; cette classe n'est qu'un mappeur
/// DTO↔chemin.
///
/// <para><b>Convention d'URL.</b> Le <c>pathPrefix</c> est relatif au
/// segment de version déjà porté par l'URL de base
/// (<c>…/api/v1/</c>) : <c>"fs"</c> résout en <c>…/api/v1/fs</c>, qui
/// correspond au <c>[Route(APIPrefix + "/fs")]</c> de
/// <c>FileSystemApiController</c>. Ne pas ré-inclure <c>api/</c>.</para>
/// </summary>
public sealed class UserFilesApiClient
{
    private const string PathPrefix = "fs";

    private readonly IYavscApiClient _api;
    private readonly Uri _baseAddress;
    private readonly Func<string> _fileServerAuthority;

    public UserFilesApiClient(
        IYavscApiClient api,
        string blogsBaseAddress,
        Func<string>? fileServerAuthority = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        if (string.IsNullOrEmpty(blogsBaseAddress))
            throw new ArgumentException("Base address is required.", nameof(blogsBaseAddress));

        _baseAddress = new Uri(blogsBaseAddress);
        _fileServerAuthority = fileServerAuthority
            ?? (() => _baseAddress.GetLeftPart(UriPartial.Authority));
        _api.Http.BaseAddress = _baseAddress;
    }

    /// <summary>
    /// Liste le contenu du sous-répertoire <paramref name="subdir"/> de
    /// l'espace perso de l'utilisateur (<c>GET fs/{subdir}</c>).
    /// </summary>
    public Task<UserDirectoryDto> ListAsync(string? subdir = null, CancellationToken ct = default)
    {
        var path = string.IsNullOrWhiteSpace(subdir) ? PathPrefix : $"{PathPrefix}/{subdir.TrimStart('/')}";
        return _api.CallAsync<UserDirectoryDto>(HttpMethod.Get, path, ct: ct);
    }

    /// <summary>
    /// Téléverse des fichiers dans le sous-répertoire
    /// <paramref name="subdir"/> (<c>POST fs/{subdir}</c> multipart).
    /// Renvoie les métadonnées des fichiers reçus.
    /// </summary>
    public Task<List<FileReceivedDto>> UploadAsync(string subdir, IReadOnlyCollection<UploadFile> files, CancellationToken ct = default)
    {
        if (files is null || files.Count == 0)
            throw new ArgumentException("At least one file is required.", nameof(files));

        var path = string.IsNullOrWhiteSpace(subdir)
            ? PathPrefix
            : $"{PathPrefix}/{subdir.TrimStart('/')}";

        return _api.CallAsync<List<FileReceivedDto>>(HttpMethod.Post, path, () => CreateMultipartContent(files), ct);
    }

    /// <summary>
    /// Téléverse un fichier depuis le disque sans le charger intégralement
    /// en mémoire. La fabrique rouvre le flux si une nouvelle tentative
    /// d'authentification est nécessaire après une réponse 401.
    /// </summary>
    public Task<List<FileReceivedDto>> UploadAsync(
        string subdir,
        string filePath,
        string? contentType = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("File path is required.", nameof(filePath));
        if (!File.Exists(filePath))
            throw new FileNotFoundException("The upload file does not exist.", filePath);

        var path = string.IsNullOrWhiteSpace(subdir)
            ? PathPrefix
            : $"{PathPrefix}/{subdir.TrimStart('/')}";
        var fileName = Path.GetFileName(filePath);

        return _api.CallAsync<List<FileReceivedDto>>(
            HttpMethod.Post,
            path,
            () => CreateMultipartContent(fileName, () => File.OpenRead(filePath), contentType),
            ct);
    }

    /// <summary>
    /// Supprime un fichier ou répertoire de l'espace perso
    /// (<c>DELETE fs/{path}</c>).
    /// </summary>
    public Task DeleteAsync(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Path is required.", nameof(path));
        return _api.CallAsync(HttpMethod.Delete, $"{PathPrefix}/{path.TrimStart('/')}", ct: ct);
    }

    public Task<byte[]> DownloadFileAsync(
        string ownerLogin, string relativePath, CancellationToken ct = default)
    {
        var source = ResolveOwnedFileUri(ownerLogin, relativePath);
        return _api.DownloadAsync(HttpMethod.Get, source.AbsoluteUri, ct);
    }

    public Uri ResolveOwnedFileUri(string ownerLogin, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(ownerLogin))
            throw new ArgumentException("The owner login is required.", nameof(ownerLogin));
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new ArgumentException("A relative path is required.", nameof(relativePath));

        var owner = ownerLogin.Trim();
        if (owner.Contains('/') || owner.Contains('\\') || owner is "." or "..")
            throw new ArgumentException("The owner login must be one path segment.", nameof(ownerLogin));
        var segments = relativePath.Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(segment => segment is "." or ".."))
            throw new ArgumentException("The relative path is invalid.", nameof(relativePath));
        var path = $"{Uri.EscapeDataString(owner)}/{string.Join('/', segments.Select(Uri.EscapeDataString))}";
        return FileServerUrlHelpers.GetUserFilesUri(_fileServerAuthority(), path);
    }

    public async Task<byte[]> DownloadFileRangeAsync(
        string ownerLogin, string relativePath, long offset, int count, long size,
        CancellationToken ct = default)
    {
        if (offset < 0 || count <= 0 || count > 256 * 1024 || offset >= size)
            throw new ArgumentOutOfRangeException(nameof(offset), "Invalid user-file byte range.");

        var source = ResolveOwnedFileUri(ownerLogin, relativePath);
        var end = offset + Math.Min(count, size - offset) - 1;
        using var response = await _api.SendAuthenticatedAsync(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, source);
            request.Headers.Range = new RangeHeaderValue(offset, end);
            return request;
        }, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var range = response.Content.Headers.ContentRange;
        if (response.StatusCode != System.Net.HttpStatusCode.PartialContent || range?.Unit != "bytes"
            || range.From != offset || range.To != end || range.Length != size)
            throw new InvalidDataException("Le serveur n'a pas respecte la plage demandee pour le fichier.");
        var length = checked((int)(end - offset + 1));
        var bytes = new byte[length];
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await stream.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
        var extra = new byte[1];
        if (await stream.ReadAsync(extra.AsMemory(), ct).ConfigureAwait(false) != 0)
            throw new InvalidDataException("Reponse fichier plus grande que la plage demandee.");
        return bytes;
    }

    /// <summary>
    /// Construit le corps <c>multipart/form-data</c> d'un téléversement :
    /// une part <c>file</c> par fichier (type MIME retombant sur
    /// <c>application/octet-stream</c>). Exposé <c>public</c> pour les
    /// tests backend qui assertent la forme filaire.
    /// </summary>
    public static HttpContent CreateMultipartContent(IReadOnlyCollection<UploadFile> files)
    {
        var content = new MultipartFormDataContent();
        foreach (var file in files)
        {
            var fileContent = new ByteArrayContent(file.Content);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(
                string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType);
            content.Add(fileContent, "file", file.FileName);
        }
        return content;
    }

    private static HttpContent CreateMultipartContent(
        string fileName,
        Func<Stream> streamFactory,
        string? contentType)
    {
        var content = new MultipartFormDataContent();
        var fileContent = new StreamContent(streamFactory());
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(
            string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
        content.Add(fileContent, "file", fileName);
        return content;
    }
}
