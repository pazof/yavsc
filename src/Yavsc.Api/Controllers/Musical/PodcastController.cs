#nullable enable

using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Yavsc.Abstract.Streaming;
using Yavsc.Api.Middleware;
using Yavsc.Api.Services;
using Yavsc.Server.Helpers;
using Yavsc.Services;
using Yavsc.Models;
using Microsoft.EntityFrameworkCore;

namespace Yavsc.ApiControllers;

[ApiController]
[ApiExplorerSettings(GroupName = "podcasts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Authorize(Policy = "ApiScope")]
[Route(Constants.APIPrefix + "/podcasts")]
[TypeFilter(typeof(PodcastExceptionFilter))]
public sealed class PodcastController(ILiveProcessor processor, IPodcastScheduleService schedule,
    ApplicationDbContext db) : ControllerBase
{
    /// <summary>Lists live broadcasts and retained replays for signed-in listeners.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<PodcastResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PodcastResponse>>> List(CancellationToken ct)
        => Ok(await schedule.ListAsync(User.GetUserId(), ct));

    /// <summary>Public announcements contain presentation details only, never the stream.</summary>
    [AllowAnonymous, HttpGet("announcements")]
    [ProducesResponseType<IReadOnlyList<PodcastAnnouncementResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Announcements(CancellationToken ct)
        => Ok(await schedule.AnnouncementsAsync(ct));

    /// <summary>Prepares a private emission; a nonempty announcement publishes its presentation.</summary>
    [HttpPost("planned")]
    [ProducesResponseType<PodcastResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Prepare(PreparePodcastRequest request, CancellationToken ct)
    {
        var response = await schedule.PrepareAsync(User.GetUserId(), request, null, ct);
        return CreatedAtAction(nameof(Get), new { id = response.Id }, response);
    }

    /// <summary>Edits an owned emission before its first start.</summary>
    [HttpPut("{id:guid}/planned")]
    [ProducesResponseType<PodcastResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid id, PreparePodcastRequest request, CancellationToken ct)
        => Ok(await schedule.PrepareAsync(User.GetUserId(), request, id, ct));

    /// <summary>Manually starts a prepared emission; retries retain the same broadcast identifier.</summary>
    [HttpPost("{id:guid}/start")]
    [ProducesResponseType<PodcastResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Start(Guid id, CancellationToken ct)
        => Ok(await schedule.StartAsync(id, User.GetUserId(), ct));

    /// <summary>Starts a broadcast owned by the current user.</summary>
    [HttpPost]
    [ProducesResponseType<PodcastResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PodcastResponse>> Create(CreatePodcastRequest request, CancellationToken ct)
    {
        var ownerId = User.GetUserId();
        if (string.IsNullOrWhiteSpace(ownerId)) return Unauthorized();
        var owner = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == ownerId, ct);
        var response = await processor.CreateAsync(ownerId, owner?.UserName ?? User.Identity?.Name ?? ownerId,
            request.Title, ct, refineReplay: request.RefineReplay, retentionDays: request.RetentionDays,
            audioOnly: request.AudioOnly, ownerFullName: owner?.FullName);
        return CreatedAtAction(nameof(Get), new { id = response.Id }, response);
    }

    /// <summary>Returns metadata and ordered committed segments.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<PodcastManifestResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PodcastManifestResponse>> Get(Guid id, CancellationToken ct)
        => Ok(await schedule.GetAsync(id, User.GetUserId(), ct));

    /// <summary>Commits an MPEG-TS segment. Identical retries are idempotent.</summary>
    [HttpPut("{id:guid}/segments/{sequence:int}")]
    [Consumes("video/mp2t")]
    [RequestSizeLimit(8 * 1024 * 1024)]
    [ProducesResponseType<PodcastResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<PodcastResponse>> Append(Guid id, int sequence,
        [FromQuery] double duration, CancellationToken ct)
    {
        var ownerId = User.GetUserId();
        if (string.IsNullOrWhiteSpace(ownerId)) return Unauthorized();
        await processor.AppendAsync(id, ownerId, sequence, duration, Request.Body, ct);
        return Ok((await schedule.GetAsync(id, ownerId, ct)).Podcast);
    }

    /// <summary>Ends the broadcast and schedules preparation of its MP4 replay.</summary>
    [HttpPost("{id:guid}/complete")]
    [ProducesResponseType<PodcastResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PodcastResponse>> Complete(Guid id,
        [FromServices] IPodcastObsService obs, CancellationToken ct)
    {
        var ownerId = User.GetUserId();
        if (string.IsNullOrWhiteSpace(ownerId)) return Unauthorized();
        if ((await schedule.GetAsync(id, ownerId, ct)).Podcast.FlowId is not null
            && (await obs.StatusAsync(id, ownerId, ct)).Enabled)
            await obs.DeactivateAsync(id, ownerId, ct);
        await processor.CompleteAsync(id, ownerId, ct);
        return Ok((await schedule.GetAsync(id, ownerId, ct)).Podcast);
    }

    /// <summary>Serves a completed MP4 replay with authenticated byte-range support.</summary>
    [HttpGet("{id:guid}/replay.mp4")]
    [HttpHead("{id:guid}/replay.mp4")]
    [Produces("video/mp4")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status206PartialContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Replay(Guid id, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        return File(await processor.OpenReplayAsync(id, ct), "video/mp4", enableRangeProcessing: true);
    }

    /// <summary>Ensures that an ended owned broadcast has a private source available for video editing.</summary>
    [HttpPost("{id:guid}/editor")]
    [HttpPost("{id:guid}/replay/retry")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> InitializeEditor(Guid id, CancellationToken ct)
    {
        var ownerId = User.GetUserId();
        if (string.IsNullOrWhiteSpace(ownerId)) return Unauthorized();
        var podcast = await processor.InitializeEditorAsync(id, ownerId, ct);
        return AcceptedAtAction(nameof(Get), new { id }, podcast);
    }

    /// <summary>Serves the authenticated event playlist, terminated for completed or interrupted replays.</summary>
    [HttpGet("{id:guid}/index.m3u8")]
    [Produces("application/vnd.apple.mpegurl")]
    public async Task<IActionResult> Playlist(Guid id, CancellationToken ct)
    {
        var viewerId = User.GetUserId();
        var manifest = await schedule.GetAsync(id, viewerId, ct);
        PodcastVisibility.EnsureOriginalsVisible(manifest.Podcast, viewerId);
        Response.Headers.CacheControl = "no-store";
        var text = new StringBuilder("#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:15\n");
        text.Append("#EXT-X-MEDIA-SEQUENCE:0\n#EXT-X-PLAYLIST-TYPE:EVENT\n");
        foreach (var segment in manifest.Segments)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"#EXTINF:{segment.DurationSeconds:0.######},\n");
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"segments/{segment.Sequence}.ts\n");
        }
        if (manifest.Podcast.State != PodcastState.Live) text.Append("#EXT-X-ENDLIST\n");
        return Content(text.ToString(), "application/vnd.apple.mpegurl", Encoding.UTF8);
    }

    /// <summary>Reads one immutable committed segment. Authentication is required on every request.</summary>
    [HttpGet("{id:guid}/segments/{sequence:int}.ts")]
    [Produces("video/mp2t")]
    public async Task<IActionResult> Segment(Guid id, int sequence, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        return File(await processor.OpenSegmentAsync(id, sequence, User.GetUserId(), ct), "video/mp2t");
    }

    /// <summary>Saves the marks and removed ranges of an owned refined replay draft.</summary>
    /// <remarks>The request revision must match the current draft revision; otherwise 409 is returned.</remarks>
    [HttpPut("{id:guid}/draft")]
    [ProducesResponseType<PodcastResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PodcastResponse>> SaveDraft(Guid id, SavePodcastDraftRequest request, CancellationToken ct)
    {
        var ownerId = User.GetUserId();
        if (string.IsNullOrWhiteSpace(ownerId)) return Unauthorized();
        await processor.SaveDraftAsync(id, ownerId, request, ct);
        return Ok((await schedule.GetAsync(id, ownerId, ct)).Podcast);
    }

    /// <summary>Queues the saved draft revision for rendering; the published MP4 is replaced atomically.</summary>
    [HttpPost("{id:guid}/draft/publish")]
    [ProducesResponseType<PodcastResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> PublishDraft(Guid id, PublishPodcastDraftRequest request, CancellationToken ct)
    {
        var ownerId = User.GetUserId();
        if (string.IsNullOrWhiteSpace(ownerId)) return Unauthorized();
        await processor.PublishDraftAsync(id, ownerId, request.Revision, ct);
        return AcceptedAtAction(nameof(Get), new { id }, (await schedule.GetAsync(id, ownerId, ct)).Podcast);
    }

    /// <summary>Serves the private seekable source of a refined replay to its owner, with byte ranges.</summary>
    [HttpGet("{id:guid}/draft/source.mp4")]
    [HttpHead("{id:guid}/draft/source.mp4")]
    [Produces("video/mp4")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status206PartialContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DraftSource(Guid id, CancellationToken ct)
    {
        var ownerId = User.GetUserId();
        if (string.IsNullOrWhiteSpace(ownerId)) return Unauthorized();
        Response.Headers.CacheControl = "private, no-store";
        return File(await processor.OpenDraftSourceAsync(id, ownerId, ct), "video/mp4", enableRangeProcessing: true);
    }

    /// <summary>
    /// Deletes the original segments, source and draft of a published refined replay. The published MP4
    /// remains but can no longer be re-edited. Repeating the request is harmless.
    /// </summary>
    [HttpDelete("{id:guid}/originals")]
    [ProducesResponseType<PodcastResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PodcastResponse>> DeleteOriginals(Guid id, CancellationToken ct)
    {
        var ownerId = User.GetUserId();
        if (string.IsNullOrWhiteSpace(ownerId)) return Unauthorized();
        await processor.DeleteOriginalsAsync(id, ownerId, ct);
        return Ok((await schedule.GetAsync(id, ownerId, ct)).Podcast);
    }

    /// <summary>Deletes an ended broadcast and releases its owner's podcast quota.</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var ownerId = User.GetUserId();
        if (string.IsNullOrWhiteSpace(ownerId)) return Unauthorized();
        await schedule.DeleteAsync(id, ownerId, ct);
        return NoContent();
    }
}
