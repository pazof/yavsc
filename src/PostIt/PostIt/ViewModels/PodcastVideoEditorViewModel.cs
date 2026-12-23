using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using LibVLCSharp.Shared;
using PostIt.Services;
using Yavsc.Abstract.Streaming;
using Yavsc.Api.Client;

namespace PostIt.ViewModels;

/// <summary>Podcast-specific video refinement built on the generic video editor.</summary>
public sealed class PodcastVideoEditorViewModel : VideoEditorViewModel
{
    private readonly PodcastApiClient _client;
    private PodcastResponse _podcast;

    public PodcastVideoEditorViewModel(PodcastApiClient client, PodcastResponse podcast)
        : base($"Edition : {podcast.Title}", podcast.Draft?.SourceBytes ?? 0,
            (long)Math.Ceiling(podcast.DurationSeconds * 1000))
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _podcast = podcast ?? throw new ArgumentNullException(nameof(podcast));
        Load(podcast, keepThumbnails: false);
    }

    public PodcastApiClient PodcastClient => _client;
    public PodcastResponse Podcast => _podcast;
    public override bool CanPersistChanges => true;
    public override string PlaybackSourceStatus => "Source privee du brouillon.";
    public override string MarkHelpText =>
        "Les temps sont ceux de la source originale. Les miniatures restent locales et sont effacees en quittant "
        + "l'editeur. Une marque nommee devient un chapitre du replay publie.";

    public override string DraftState => _podcast.Draft switch
    {
        null => "Brouillon indisponible.",
        { State: PodcastDraftState.Publishing } draft =>
            $"Publication de la revision {draft.Revision} en cours : modification impossible.",
        { State: not PodcastDraftState.Ready } => "Brouillon non modifiable pour le moment.",
        { Error: { Length: > 0 } error } => $"Derniere publication en echec : {error}",
        { PublishedRevision: { } published } draft when published == draft.Revision =>
            $"Revision {draft.Revision} publiee.",
        var draft => $"Revision {draft.Revision}, non publiee."
    };

    public override bool CanEdit => !IsBusy
        && _podcast.Draft?.State == PodcastDraftState.Ready
        && !_podcast.OriginalsDeleted;

    protected override bool CanPublish => CanEdit
        && (IsDirty || _podcast.Draft?.PublishedRevision != _podcast.Draft?.Revision);

    public override MediaInput CreateMediaInput()
        => new PodcastReplayMediaInput(_client, _podcast.Id, SourceBytes, draftSource: true);

    protected override async Task<bool> SaveCoreAsync()
    {
        IsBusy = true;
        try
        {
            var draft = _podcast.Draft ?? throw new InvalidOperationException("Brouillon indisponible.");
            var saved = await _client.SaveDraftAsync(_podcast.Id, new SavePodcastDraftRequest
            {
                Revision = draft.Revision,
                Marks = Marks.Select(mark => mark.TimeMs).ToArray(),
                RemovedRanges = RemovedRanges
                    .Select(range => new PodcastDraftRange(range.StartMs, range.EndMs))
                    .ToArray(),
                Chapters = Marks
                    .Select(mark => (mark.TimeMs, Title: ReplayEditPlan.ChapterTitle(mark.Title)))
                    .Where(chapter => chapter.Title is not null)
                    .Select(chapter => new PodcastChapter(chapter.TimeMs, chapter.Title!))
                    .ToArray()
            });
            Load(saved, keepThumbnails: true);
            Status = $"Brouillon enregistre (revision {saved.Draft?.Revision}).";
            return true;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            Status = "Enregistrement refuse : le brouillon a ete modifie ailleurs ou n'est plus modifiable. "
                + "Rechargez-le (vos modifications locales seront perdues).";
            return false;
        }
        catch (Exception ex)
        {
            Status = $"Enregistrement impossible : {ex.Message}";
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    protected override async Task ReloadCoreAsync()
    {
        IsBusy = true;
        try
        {
            var manifest = await _client.GetAsync(_podcast.Id);
            Load(manifest.Podcast, keepThumbnails: true);
            Status = "Brouillon recharge depuis le serveur.";
        }
        catch (Exception ex)
        {
            Status = $"Rechargement impossible : {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    protected override async Task PublishCoreAsync()
    {
        if (IsDirty && !await SaveAsync()) return;
        IsBusy = true;
        try
        {
            var draft = _podcast.Draft ?? throw new InvalidOperationException("Brouillon indisponible.");
            Load(await _client.PublishDraftAsync(_podcast.Id, draft.Revision), keepThumbnails: true);
            Status = $"Publication de la revision {draft.Revision} demandee ; le MP4 remplacera le replay une fois prepare.";
        }
        catch (Exception ex)
        {
            Status = $"Publication impossible : {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Load(PodcastResponse podcast, bool keepThumbnails)
    {
        _podcast = podcast;
        UpdateSourceMetadata(
            podcast.Draft?.SourceBytes ?? 0,
            (long)Math.Ceiling(podcast.DurationSeconds * 1000));
        LoadPlan(
            podcast.Draft?.Marks ?? [],
            (podcast.Draft?.RemovedRanges ?? [])
                .Select(range => new ReplayRangeItem(range.StartMs, range.EndMs)),
            podcast.Draft?.Chapters ?? [],
            keepThumbnails);
        OnPropertyChanged(nameof(Podcast));
        OnPropertyChanged(nameof(DraftState));
    }
}
