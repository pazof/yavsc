using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LibVLCSharp.Shared;
using PostIt.Services;
using Yavsc.Abstract.Streaming;
using Yavsc.Api.Client;

namespace PostIt.ViewModels;

/// <summary>
/// Common playback, mark and range editing for a video source. A personal
/// file starts with an empty mark set and can be reviewed locally; podcast
/// editing subclasses this model to add server persistence and publication.
/// </summary>
public partial class VideoEditorViewModel : ViewModelBase
{
    public const int MaxMarks = 500;
    private readonly UserFilesApiClient? _filesClient;
    private readonly string? _ownerLogin;
    private readonly string? _userFilePath;
    private long _sourceDurationMs;
    private string _status = "";
    private bool _busy;
    private bool _dirty;
    private int _timelineRevision;

    public VideoEditorViewModel(
        UserFilesApiClient client,
        string ownerLogin,
        FileEntryDto file,
        string relativePath)
        : this(SourceTitle(file, relativePath), file?.Size ?? 0, 0)
    {
        if (file is null) throw new ArgumentNullException(nameof(file));
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new ArgumentException("A relative path is required.", nameof(relativePath));
        _filesClient = client ?? throw new ArgumentNullException(nameof(client));
        _ownerLogin = ownerLogin ?? throw new ArgumentNullException(nameof(ownerLogin));
        _userFilePath = relativePath.Replace('\\', '/').Trim('/');
    }

    protected VideoEditorViewModel(string title, long sourceBytes, long sourceDurationMs)
    {
        Title = string.IsNullOrWhiteSpace(title) ? "Video" : title.Trim();
        SourceBytes = sourceBytes;
        _sourceDurationMs = sourceDurationMs;
        AddMarkCommand = new AsyncRelayCommand(AddMarkAsync,
            () => CanEdit && SourceDurationMs > 0 && Marks.Count < MaxMarks);
        GoToMarkCommand = new RelayCommand<ReplayMarkItem>(mark =>
        {
            if (mark is not null) SeekRequested?.Invoke(mark.TimeMs);
        });
        RemoveMarkCommand = new RelayCommand<ReplayMarkItem>(RemoveMark, _ => CanEdit);
        ClearMarksCommand = new RelayCommand(ClearMarks, () => CanEdit && Marks.Count > 0);
        SetRangeStartCommand = new RelayCommand<ReplayMarkItem>(mark => Select(mark, start: true), _ => CanEdit);
        SetRangeEndCommand = new RelayCommand<ReplayMarkItem>(mark => Select(mark, start: false), _ => CanEdit);
        ClearSelectionCommand = new RelayCommand(() =>
        {
            RangeStart = null;
            RangeEnd = null;
        }, () => RangeStart is not null || RangeEnd is not null);
        RemoveSelectionCommand = new RelayCommand(RemoveSelection,
            () => CanEdit && RangeStart is not null && RangeEnd is not null);
        RestoreRangeCommand = new RelayCommand<ReplayRangeItem>(RestoreRange, _ => CanEdit);
        SaveCommand = new AsyncRelayCommand(() => SaveAsync(), () => CanPersistChanges && CanEdit && IsDirty);
        ReloadCommand = new AsyncRelayCommand(ReloadAsync, () => CanPersistChanges && !IsBusy);
        PublishCommand = new AsyncRelayCommand(PublishAsync, () => CanPublish);
    }

    public string Title { get; }
    public long SourceBytes { get; private set; }
    public long SourceDurationMs => _sourceDurationMs;
    internal int TimelineRevision => _timelineRevision;
    public string? UserFilePath => _userFilePath;
    public ObservableCollection<ReplayMarkItem> Marks { get; } = new();
    public ObservableCollection<ReplayRangeItem> RemovedRanges { get; } = new();

    public event Action<long>? SeekRequested;
    public Func<CancellationToken, Task<Bitmap?>>? CaptureThumbnail { get; set; }

    [ObservableProperty]
    public partial long CurrentTimeMs { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectionSummary))]
    public partial ReplayMarkItem? RangeStart { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectionSummary))]
    public partial ReplayMarkItem? RangeEnd { get; set; }

    public string CurrentTime => ReplayControlsState.FormatPreciseTime(CurrentTimeMs);

    public string SelectionSummary => (RangeStart, RangeEnd) switch
    {
        (null, null) => "Choisissez une marque de debut et une marque de fin.",
        ({ } start, null) => $"Debut {start.Time} ; choisissez la marque de fin.",
        (null, { } end) => $"Fin {end.Time} ; choisissez la marque de debut.",
        var (start, end) =>
            $"Plage a supprimer : {start.Time} → {end.Time}. L'image de la marque de debut est supprimee, celle de la marque de fin est conservee."
    };

    public virtual string DurationSummary
    {
        get
        {
            if (SourceDurationMs <= 0) return "Duree de la source non encore detectee.";
            var removed = RemovedRanges.Sum(range => range.EndMs - range.StartMs);
            return $"Source : {ReplayControlsState.FormatPreciseTime(SourceDurationMs)} ; resultat estime : "
                + $"{ReplayControlsState.FormatPreciseTime(Math.Max(0, SourceDurationMs - removed))} "
                + $"({RemovedRanges.Count} plage(s) supprimee(s)).";
        }
    }

    public sealed class VideoEditorDesignViewModel : VideoEditorViewModel
    {
        public VideoEditorDesignViewModel()
            : base("Apercu video", 1, 60_000)
        {
        }
    }

    public virtual string DraftState => CanPersistChanges
        ? "Brouillon serveur."
        : $"Fichier personnel : {_userFilePath}. Les marques de cette session sont locales.";

    public virtual string MarkHelpText =>
        "Les temps sont ceux de la source originale. Les miniatures, marques et plages restent locales "
        + "et sont effacees en quittant l'editeur.";

    public virtual string PlaybackSourceStatus => $"Fichier personnel : {_userFilePath}";

    public virtual bool CanPersistChanges => false;
    public bool ShowLocalOnlyNotice => !CanPersistChanges;

    public string Status
    {
        get => _status;
        protected set => SetProperty(ref _status, value);
    }

    public bool IsBusy
    {
        get => _busy;
        protected set
        {
            if (SetProperty(ref _busy, value)) UpdateCommands();
        }
    }

    public bool IsDirty
    {
        get => _dirty;
        protected set
        {
            if (SetProperty(ref _dirty, value)) UpdateCommands();
        }
    }

    public virtual bool CanEdit => !IsBusy && SourceBytes > 0;
    public IAsyncRelayCommand AddMarkCommand { get; }
    public IRelayCommand<ReplayMarkItem> GoToMarkCommand { get; }
    public IRelayCommand<ReplayMarkItem> RemoveMarkCommand { get; }
    public IRelayCommand ClearMarksCommand { get; }
    public IRelayCommand<ReplayMarkItem> SetRangeStartCommand { get; }
    public IRelayCommand<ReplayMarkItem> SetRangeEndCommand { get; }
    public IRelayCommand ClearSelectionCommand { get; }
    public IRelayCommand RemoveSelectionCommand { get; }
    public IRelayCommand<ReplayRangeItem> RestoreRangeCommand { get; }
    public IAsyncRelayCommand SaveCommand { get; }
    public IAsyncRelayCommand ReloadCommand { get; }
    public IAsyncRelayCommand PublishCommand { get; }
    public override bool CanNavigateNext { get => false; protected set { } }
    public override bool CanNavigatePrevious { get => true; protected set { } }

    protected virtual bool CanPublish => false;

    public virtual MediaInput CreateMediaInput()
    {
        if (_filesClient is null || _ownerLogin is null || _userFilePath is null)
            throw new InvalidOperationException("Source video personnelle indisponible.");
        return new UserFileReplayMediaInput(
            _filesClient, _ownerLogin, _userFilePath, SourceBytes);
    }

    /// <summary>Receives the duration discovered by LibVLC for local files.</summary>
    public virtual void SetMediaDurationMs(long durationMs)
    {
        var detected = Math.Max(_sourceDurationMs, durationMs);
        if (CanPersistChanges || durationMs <= 0 || detected == _sourceDurationMs) return;
        _sourceDurationMs = detected;
        OnPropertyChanged(nameof(SourceDurationMs));
        OnPropertyChanged(nameof(DurationSummary));
        UpdateCommands();
    }

    partial void OnCurrentTimeMsChanged(long value) => OnPropertyChanged(nameof(CurrentTime));
    partial void OnRangeStartChanged(ReplayMarkItem? oldValue, ReplayMarkItem? newValue)
        => UpdateSelection(oldValue, newValue);
    partial void OnRangeEndChanged(ReplayMarkItem? oldValue, ReplayMarkItem? newValue)
        => UpdateSelection(oldValue, newValue);

    private void UpdateSelection(ReplayMarkItem? oldValue, ReplayMarkItem? newValue)
    {
        if (oldValue is not null)
            oldValue.IsSelected = ReferenceEquals(oldValue, RangeStart) || ReferenceEquals(oldValue, RangeEnd);
        if (newValue is not null) newValue.IsSelected = true;
        UpdateCommands();
    }

    private async Task AddMarkAsync()
    {
        if (SourceDurationMs <= 0)
        {
            Status = "La duree de la video n'est pas encore disponible.";
            return;
        }
        var time = Math.Clamp(CurrentTimeMs, 0, SourceDurationMs);
        if (Marks.Any(mark => mark.TimeMs == time))
        {
            Status = $"Une marque existe deja a {ReplayControlsState.FormatPreciseTime(time)}.";
            return;
        }
        var mark = Track(new ReplayMarkItem(time));
        var index = Marks.TakeWhile(existing => existing.TimeMs < time).Count();
        Marks.Insert(index, mark);
        UpdateRemovedMarks();
        MarkTimelineChanged();
        IsDirty = true;
        Status = $"Marque ajoutee a {mark.Time}.";
        UpdateCommands();
        if (CaptureThumbnail is { } capture)
        {
            try
            {
                mark.Thumbnail = await capture(CancellationToken.None);
            }
            catch (Exception ex)
            {
                Status = $"Marque ajoutee a {mark.Time}, sans miniature : {ex.Message}";
            }
        }
    }

    private ReplayMarkItem Track(ReplayMarkItem mark)
    {
        mark.PropertyChanged += (_, args) =>
        {
            if (!Marks.Contains(mark)) return;
            if (args.PropertyName == nameof(ReplayMarkItem.Title)) IsDirty = true;
            if (args.PropertyName is nameof(ReplayMarkItem.Title)
                or nameof(ReplayMarkItem.IsRemoved)
                or nameof(ReplayMarkItem.IsSelected))
                MarkTimelineChanged();
        };
        return mark;
    }

    private void RemoveMark(ReplayMarkItem? mark)
    {
        if (mark is null || !Marks.Remove(mark)) return;
        if (ReferenceEquals(RangeStart, mark)) RangeStart = null;
        if (ReferenceEquals(RangeEnd, mark)) RangeEnd = null;
        mark.Thumbnail?.Dispose();
        MarkTimelineChanged();
        IsDirty = true;
        UpdateCommands();
    }

    private void ClearMarks()
    {
        RangeStart = null;
        RangeEnd = null;
        foreach (var mark in Marks) mark.Thumbnail?.Dispose();
        Marks.Clear();
        MarkTimelineChanged();
        IsDirty = true;
        UpdateCommands();
    }

    private void Select(ReplayMarkItem? mark, bool start)
    {
        if (mark is null) return;
        if (start) RangeStart = mark;
        else RangeEnd = mark;
        if (ReferenceEquals(RangeStart, RangeEnd))
        {
            if (start) RangeEnd = null;
            else RangeStart = null;
        }
    }

    private void RemoveSelection()
    {
        if (RangeStart is not { } start || RangeEnd is not { } end) return;
        var range = new ReplayRange(Math.Min(start.TimeMs, end.TimeMs), Math.Max(start.TimeMs, end.TimeMs));
        if (!TrySetRanges(RemovedRanges
                .Select(existing => new ReplayRange(existing.StartMs, existing.EndMs))
                .Append(range)))
            return;
        RangeStart = null;
        RangeEnd = null;
        Status = CanPersistChanges
            ? "Plage ajoutee aux suppressions. Les marques qu'elle contient seront retirees a l'enregistrement."
            : "Plage ajoutee a la selection locale.";
    }

    private void RestoreRange(ReplayRangeItem? range)
    {
        if (range is null) return;
        if (TrySetRanges(RemovedRanges
                .Where(existing => existing != range)
                .Select(existing => new ReplayRange(existing.StartMs, existing.EndMs))))
            Status = $"Plage {range.Label} retablie.";
    }

    private bool TrySetRanges(IEnumerable<ReplayRange> ranges)
    {
        IReadOnlyList<ReplayRange> normalized;
        try
        {
            normalized = ReplayEditPlan.RemovedRanges(ranges.ToArray(), SourceDurationMs);
        }
        catch (ArgumentException ex)
        {
            Status = $"Plage refusee : {ex.Message.Split(" (Parameter")[0]}";
            return false;
        }
        RemovedRanges.Clear();
        foreach (var range in normalized) RemovedRanges.Add(new(range.StartMs, range.EndMs));
        UpdateRemovedMarks();
        IsDirty = true;
        OnPropertyChanged(nameof(DurationSummary));
        UpdateCommands();
        return true;
    }

    private void UpdateRemovedMarks()
    {
        foreach (var mark in Marks)
            mark.IsRemoved = RemovedRanges.Any(range => mark.TimeMs >= range.StartMs && mark.TimeMs < range.EndMs);
    }

    /// <summary>Saves local changes; returns false when this source is not server-persistable.</summary>
    public async Task<bool> SaveAsync()
    {
        if (!CanPersistChanges)
        {
            Status = "Cette video personnelle n'a pas de brouillon serveur ; les marques restent locales.";
            return false;
        }
        return await SaveCoreAsync();
    }

    protected virtual Task<bool> SaveCoreAsync()
        => Task.FromResult(false);

    private async Task ReloadAsync()
    {
        if (CanPersistChanges) await ReloadCoreAsync();
    }

    protected virtual Task ReloadCoreAsync() => Task.CompletedTask;

    private async Task PublishAsync()
    {
        if (CanPublish) await PublishCoreAsync();
    }

    protected virtual Task PublishCoreAsync() => Task.CompletedTask;

    protected void LoadPlan(
        IEnumerable<long> marks,
        IEnumerable<ReplayRangeItem> removedRanges,
        IEnumerable<PodcastChapter> chapters,
        bool keepThumbnails)
    {
        var markTimes = marks.Order().ToArray();
        var thumbnails = keepThumbnails
            ? Marks.Where(mark => mark.Thumbnail is not null).ToDictionary(mark => mark.TimeMs, mark => mark.Thumbnail)
            : new Dictionary<long, Bitmap?>();
        foreach (var mark in Marks)
            if (!markTimes.Contains(mark.TimeMs)) mark.Thumbnail?.Dispose();

        RangeStart = null;
        RangeEnd = null;
        Marks.Clear();
        var titles = chapters.ToDictionary(chapter => chapter.TimeMs, chapter => chapter.Title);
        foreach (var time in markTimes)
            Marks.Add(Track(new ReplayMarkItem(time)
            {
                Thumbnail = thumbnails.GetValueOrDefault(time),
                Title = titles.GetValueOrDefault(time)
            }));
        RemovedRanges.Clear();
        foreach (var range in removedRanges.OrderBy(range => range.StartMs))
            RemovedRanges.Add(range);
        UpdateRemovedMarks();
        IsDirty = false;
        OnPropertyChanged(nameof(DurationSummary));
        UpdateCommands();
        MarkTimelineChanged();
    }

    protected void UpdateSourceMetadata(long sourceBytes, long sourceDurationMs)
    {
        SourceBytes = sourceBytes;
        _sourceDurationMs = sourceDurationMs;
        OnPropertyChanged(nameof(SourceBytes));
        OnPropertyChanged(nameof(SourceDurationMs));
        OnPropertyChanged(nameof(DurationSummary));
        UpdateCommands();
    }

    protected void UpdateCommands()
    {
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanPersistChanges));
        OnPropertyChanged(nameof(ShowLocalOnlyNotice));
        AddMarkCommand?.NotifyCanExecuteChanged();
        RemoveMarkCommand?.NotifyCanExecuteChanged();
        ClearMarksCommand?.NotifyCanExecuteChanged();
        SetRangeStartCommand?.NotifyCanExecuteChanged();
        SetRangeEndCommand?.NotifyCanExecuteChanged();
        ClearSelectionCommand?.NotifyCanExecuteChanged();
        RemoveSelectionCommand?.NotifyCanExecuteChanged();
        RestoreRangeCommand?.NotifyCanExecuteChanged();
        SaveCommand?.NotifyCanExecuteChanged();
        ReloadCommand?.NotifyCanExecuteChanged();
        PublishCommand?.NotifyCanExecuteChanged();
    }

    private static string SourceTitle(FileEntryDto? file, string? relativePath)
    {
        if (!string.IsNullOrWhiteSpace(file?.Name)) return file.Name.Trim();
        return System.IO.Path.GetFileName(relativePath ?? string.Empty);
    }

    private void MarkTimelineChanged() => _timelineRevision = unchecked(_timelineRevision + 1);

    /// <summary>Releases the local thumbnails when leaving the editor.</summary>
    public void ReleaseThumbnails()
    {
        foreach (var mark in Marks)
        {
            mark.Thumbnail?.Dispose();
            mark.Thumbnail = null;
        }
    }
}
