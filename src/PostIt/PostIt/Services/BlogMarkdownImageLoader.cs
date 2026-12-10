using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using LiveMarkdown.Avalonia;

namespace PostIt.Services;

internal sealed class BlogMarkdownImageLoader(
    Func<YavscApiClient?> getClient,
    AsyncImageLoaderHandler? externalLoader = null) : AsyncImageLoaderHandler
{
    public override IEnumerable<string> SupportedSchemes => [Uri.UriSchemeHttp, Uri.UriSchemeHttps];

    public override async Task<Stream> LoadAsync(Uri uri, CancellationToken cancellationToken)
    {
        var client = getClient();
        if (client is not null
            && client.HasValidSession
            && BlogResourceService.IsUserResource(uri, client.Settings.Authentication.Authority))
        {
            var bytes = await client.DownloadAsync(HttpMethod.Get, uri.AbsoluteUri, cancellationToken);
            return new MemoryStream(bytes, writable: false);
        }

        return await (externalLoader ?? HttpAsyncImageLoaderHandler.Shared).LoadAsync(uri, cancellationToken);
    }
}

internal sealed class UncachedMarkdownImages : AsyncImageLoaderCache
{
    public static UncachedMarkdownImages Shared { get; } = new();

    public override Task<AsyncImageLoaderCacheEntry?> GetAsync(Uri uri, CancellationToken cancellationToken)
        => Task.FromResult<AsyncImageLoaderCacheEntry?>(null);

    public override Task SetAsync(Uri uri, Stream stream, AsyncImageLoaderCacheMetadata metadata, CancellationToken cancellationToken)
        => Task.CompletedTask;
}