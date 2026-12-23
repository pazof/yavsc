using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LibVLCSharp.Shared;
using PostIt.Services;
using PostIt.Helpers;
using Yavsc.Abstract.Identity;
using Yavsc.Abstract.Streaming;
using Yavsc.Api.Client;

namespace PostIt.ViewModels;

public partial class PodcastsPageViewModel : ViewModelBase
{
    public const string DefaultLiveTitle = Settings.PodcastDefaultTitleFallback;
    private readonly PodcastApiClient _client;
    private readonly YavscApiClient _api;
    private readonly SessionStatusViewModel _session;
    private CancellationTokenSource _pageCancellation = new();
    private PodcastBroadcaster? _broadcaster;
    private string? _ownerId;
    private string _title = "";
    private string _status = "";
    private bool _isBroadcasting;
    private bool _busy;
    private CaptureDevice? _camera;
    private CaptureDevice? _microphone;
    private PodcastResponse? _selected;
    private Control? _capturePreview;
    private bool _restoringPreferences;
    private bool _keepScreenOnDuringCapture;
    private bool _blurPodcastBackground;
    private Guid? _obsPodcastId;
    private int _obsVersion;
    private bool _openingSection;
    private bool _audioOnly;
    private string? _ownerName;
    private string? _ownerFullName;
    private string? _audioAvatarPath;
    [ObservableProperty] public partial string ObsServerUrl { get; set; } = "";
    [ObservableProperty] public partial string ObsStreamKey { get; set; } = "";
    [ObservableProperty] public partial string ObsStatus { get; set; } = "";
    private IDisposable? _screenAwake;
    public bool SupportsCaptureScreenAwake => OperatingSystem.IsAndroid();
    public bool SupportsPodcastBackgroundBlur => !AudioOnly && Platform.CreateBlurredPodcastCaptureAsync is not null
        && Platform.CreateBlurredPodcastPreviewAsync is not null;
    public bool CanChangePodcastBackgroundBlur => !IsCapturing && !IsBusy;
    public bool BlurPodcastBackground
    {
        get => _blurPodcastBackground;
        set
        {
            if (!SetProperty(ref _blurPodcastBackground, value)) return;
            if (!_restoringPreferences)
            {
                _api.Settings.PodcastBlurBackground = value;
                SavePreferences();
            }
        }
    }
    public bool KeepScreenOnDuringCapture
    {
        get => _keepScreenOnDuringCapture;
        set
        {
            if (!SetProperty(ref _keepScreenOnDuringCapture, value)) return;
            UpdateScreenAwake();
            if (!_restoringPreferences)
            {
                _api.Settings.PodcastKeepScreenOn = value;
                SavePreferences();
            }
        }
    }

    private void UpdateScreenAwake()
    {
        if (KeepScreenOnDuringCapture && IsCapturing)
            _screenAwake ??= Platform.ScreenAwake.Acquire();
        else
        {
            _screenAwake?.Dispose();
            _screenAwake = null;
        }
    }

    private readonly SemaphoreSlim _previewGate = new(1, 1);
    private IPodcastCapture? _previewCapture;
    public bool IsPreviewing => _previewCapture is not null;
    public bool IsCapturing => IsPreviewing || IsBroadcasting;
    public bool HasCapturePreview => CapturePreview is not null;
    public bool AudioOnly
    {
        get => _audioOnly;
        set
        {
            if (!SetProperty(ref _audioOnly, value)) return;
            OnPropertyChanged(nameof(SupportsPodcastBackgroundBlur));
            UpdateCommands();
        }
    }
    public string OwnerDisplayName => string.IsNullOrWhiteSpace(_ownerFullName)
        ? _ownerName ?? ""
        : string.IsNullOrWhiteSpace(_ownerName) ? _ownerFullName : $"{_ownerFullName} (@{_ownerName})";
    public string OwnerAvatarUrl
    {
        get
        {
            var root = new Uri(_api.Settings.Authentication.Authority.TrimEnd('/') + "/");
            var path = string.IsNullOrWhiteSpace(_ownerName)
                ? "images/Users/icon_user.png"
                : $"avatars/{Uri.EscapeDataString(_ownerName)}.png";
            return new Uri(root, path).AbsoluteUri;
        }
    }
    public Control? CapturePreview
    {
        get => _capturePreview;
        private set
        {
            if (SetProperty(ref _capturePreview, value)) OnPropertyChanged(nameof(HasCapturePreview));
        }
    }

    public ObservableCollection<PodcastResponse> Podcasts { get; } = new();
    public ObservableCollection<CaptureDevice> Cameras { get; } = new();
    public ObservableCollection<CaptureDevice> Microphones { get; } = new();
    public bool CanBroadcast => Platform.CreatePodcastCaptureAsync is not null
        || Platform.CreateAudioPodcastCaptureAsync is not null
        || (!OperatingSystem.IsAndroid() && (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()));


    public string Title
    {
        get => _title;
        set
        {
            if (!SetProperty(ref _title, value)) return;
            UpdateCommands();
            if (!_restoringPreferences)
            {
                _api.Settings.PodcastDefaultTitle =
                    string.IsNullOrWhiteSpace(value) ? DefaultLiveTitle : value.Trim();
                SavePreferences();
            }
        }
    }

    [ObservableProperty]
    public partial DateTimeOffset? ScheduledDate { get; set; } = DateTimeOffset.Now.AddDays(1);
    [ObservableProperty]
    public partial TimeSpan? ScheduledTime { get; set; } = new TimeSpan(20, 0, 0);
    [ObservableProperty]
    public partial decimal PlannedDurationMinutes { get; set; } = 60;
    [ObservableProperty]
    public partial bool PublishAnnouncement { get; set; }
    [ObservableProperty]
    public partial string Announcement { get; set; } = "";
    /// <summary>Keeps the replay private until the owner refines and publishes it.</summary>
    [ObservableProperty]
    public partial bool RefineReplay { get; set; }
    [ObservableProperty]
    public partial decimal RetentionDays { get; set; } = PodcastRetention.DefaultDays;
    public int MaxRetentionDays => PodcastRetention.MaxDays;

    public bool HasDraftSummary => DraftSummary.Length > 0;
    /// <summary>Owner-only state of the refined replay of the selected emission.</summary>
    public string DraftSummary
    {
        get
        {
            if (SelectedPodcast is not { RefineReplay: true } p || p.OwnerId != _ownerId || p.State is PodcastState.Planned or PodcastState.Live)
                return "";
            var lines = new List<string>();
            lines.Add(p.Draft switch
            {
                null => "Source d'edition : non initialisee.",
                { State: PodcastDraftState.Preparing } => "Source d'edition : preparation en cours.",
                { State: PodcastDraftState.Failed } d => $"Edition en echec : {d.Error}",
                { State: PodcastDraftState.Publishing } d => $"Publication de la revision {d.Revision} en cours.",
                { PublishedRevision: { } published } d when published == d.Revision => $"Revision {d.Revision} publiee.",
                var d => $"Edition prete (revision {d.Revision}, {d.RemovedRanges.Count} plage(s) supprimee(s)), non publiee."
            });
            if (p.OriginalsDeleted) lines.Add("Originaux supprimes : seul le MP4 publie reste disponible.");
            else if (p.OriginalsExpireAt is { } expiry)
                lines.Add($"Originaux conserves jusqu'au {expiry.ToLocalTime():g}"
                    + (p.Replay?.State == PodcastReplayState.Ready ? "." : " ; sans publication d'ici la, l'emission sera supprimee."));
            else if (p.RetentionDays == 0) lines.Add("Originaux supprimes des la publication.");
            return string.Join(Environment.NewLine, lines);
        }
    }

    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public bool IsBroadcasting
    {
        get => _isBroadcasting;
        private set
        {
            if (!SetProperty(ref _isBroadcasting, value)) return;
            OnPropertyChanged(nameof(IsCapturing));
            OnPropertyChanged(nameof(CanChangePodcastBackgroundBlur));
            UpdateScreenAwake();
            UpdateCommands();
        }
    }

    public bool IsBusy
    {
        get => _busy;
        private set
        {
            if (!SetProperty(ref _busy, value)) return;
            OnPropertyChanged(nameof(CanChangePodcastBackgroundBlur));
            UpdateCommands();
        }
    }

    public CaptureDevice? SelectedCamera
    {
        get => _camera;
        set
        {
            if (!SetProperty(ref _camera, value)) return;
            UpdateCommands();
            if (!_restoringPreferences && value != null)
            {
                _api.Settings.PodcastCameraId = value.Value;
                SavePreferences();
            }
        }
    }

    public CaptureDevice? SelectedMicrophone
    {
        get => _microphone;
        set
        {
            if (!SetProperty(ref _microphone, value)) return;
            UpdateCommands();
            if (!_restoringPreferences && value != null)
            {
                _api.Settings.PodcastMicrophoneId = value.Value;
                SavePreferences();
            }
        }
    }

    public PodcastResponse? SelectedPodcast
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value)) return;
            if (_obsPodcastId != value?.Id) ClearObsCredentials();
            if (value is { State: PodcastState.Planned } && value.OwnerId == _ownerId)
            {
                _title = value.Title;
                OnPropertyChanged(nameof(Title));
                ScheduledDate = value.ScheduledStartAt?.ToLocalTime();
                ScheduledTime = value.ScheduledStartAt?.ToLocalTime().TimeOfDay;
                PlannedDurationMinutes = value.PlannedDurationMinutes ?? 60;
                Announcement = value.PublicAnnouncement ?? "";
                PublishAnnouncement = !string.IsNullOrEmpty(Announcement);
                RefineReplay = value.RefineReplay;
                RetentionDays = value.RetentionDays;
                AudioOnly = value.AudioOnly;
            }
            OnPropertyChanged(nameof(DraftSummary));
            OnPropertyChanged(nameof(HasDraftSummary));
            UpdateCommands();
        }
    }

    public IAsyncRelayCommand RefreshCommand { get; }
    public IRelayCommand DetectDevicesCommand { get; }
    public IAsyncRelayCommand StartCommand { get; }
    public IAsyncRelayCommand PreviewCommand { get; }
    public IAsyncRelayCommand StopPreviewCommand { get; }
    public IAsyncRelayCommand PrepareCommand { get; }
    public IAsyncRelayCommand UpdatePlanCommand { get; }
    public IRelayCommand NewPlanCommand { get; }
    public IAsyncRelayCommand StopCommand { get; }
    public IAsyncRelayCommand PlayCommand { get; }
    public IAsyncRelayCommand FinishCommand { get; }
    public IAsyncRelayCommand DeleteCommand { get; }
    public IAsyncRelayCommand EditVideoCommand { get; }
    public IAsyncRelayCommand PublishDraftCommand { get; }
    public IAsyncRelayCommand DeleteOriginalsCommand { get; }
    public IAsyncRelayCommand ActivateObsCommand { get; }
    public IAsyncRelayCommand DeactivateObsCommand { get; }
    public IAsyncRelayCommand OpenPreparationCommand { get; }
    public IAsyncRelayCommand OpenLiveCommand { get; }
    public IAsyncRelayCommand OpenReplaysCommand { get; }
    public override bool CanNavigateNext { get => false; protected set { } }
    public override bool CanNavigatePrevious { get => !IsBroadcasting; protected set { } }
    public PodcastPreparationViewModel Preparation { get; }
    public PodcastLiveViewModel Live { get; }
    public PodcastReplaysViewModel Replays { get; }

    public PodcastsPageViewModel(PodcastApiClient client, YavscApiClient api, SessionStatusViewModel session)
    {
        _client = client;
        _api = api;
        _session = session;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
        ActivateObsCommand = new AsyncRelayCommand(ActivateObsAsync,
            () => !IsBusy && !IsCapturing && _session.IsLoggedIn
                && SelectedPodcast is { State: PodcastState.Planned } p && p.OwnerId == _ownerId);
        DeactivateObsCommand = new AsyncRelayCommand(DeactivateObsAsync,
            () => !IsBusy && !IsBroadcasting && _session.IsLoggedIn
                && SelectedPodcast is { FlowId: not null } p && p.OwnerId == _ownerId);
        DetectDevicesCommand = new RelayCommand(DetectDevices, () => CanBroadcast && !IsCapturing && !IsBusy);
        PreviewCommand = new AsyncRelayCommand(StartPreviewAsync,
            () => CanBroadcast && !AudioOnly && !IsCapturing && !IsBusy && _session.IsLoggedIn
                && SelectedCamera is not null);
        StopPreviewCommand = new AsyncRelayCommand(() => StopPreviewAsync(), () => IsPreviewing && !IsBusy);
        StartCommand = new AsyncRelayCommand(StartAsync,
            () => CanBroadcast && !IsBroadcasting && !IsBusy && _session.IsLoggedIn
                && ((AudioOnly || SelectedCamera is null)
                    ? SelectedMicrophone is { Value.Length: > 0 }
                    : SelectedCamera is not null)
                && SelectedPodcast is not { State: PodcastState.Live or PodcastState.Interrupted }
                && (SelectedPodcast is not { State: PodcastState.Planned } p || p.OwnerId == _ownerId));
        PrepareCommand = new AsyncRelayCommand(() => SavePlanAsync(false),
            () => !IsBusy && !IsBroadcasting && _session.IsLoggedIn && !string.IsNullOrWhiteSpace(Title));
        UpdatePlanCommand = new AsyncRelayCommand(() => SavePlanAsync(true),
            () => !IsBusy && !IsBroadcasting && SelectedPodcast is { State: PodcastState.Planned } p && p.OwnerId == _ownerId);
        NewPlanCommand = new RelayCommand(() =>
        {
            SelectedPodcast = null;
            Title = _api.Settings.PodcastDefaultTitle;
        }, () => !IsBusy && !IsBroadcasting);
        StopCommand = new AsyncRelayCommand(StopAsync, () => IsBroadcasting && !IsBusy);
        PlayCommand = new AsyncRelayCommand(PlayAsync,
            () => SelectedPodcast is { } podcast
                && (podcast.SegmentCount > 0
                    || podcast.Replay?.State == PodcastReplayState.Ready)
                && !IsBroadcasting && !IsBusy);
        FinishCommand = new AsyncRelayCommand(FinishAsync,
            () => SelectedPodcast is { State: PodcastState.Live or PodcastState.Interrupted } p
                && p.OwnerId == _ownerId && !IsBroadcasting && !IsBusy);
        DeleteCommand = new AsyncRelayCommand(DeleteAsync,
            () => SelectedPodcast is { State: not PodcastState.Live } p
                && p.OwnerId == _ownerId && !IsBroadcasting && !IsBusy);
        EditVideoCommand = new AsyncRelayCommand(EditVideoAsync,
            () => CanEditVideo() && !IsBroadcasting && !IsBusy);
        PublishDraftCommand = new AsyncRelayCommand(PublishDraftAsync,
            () => SelectedPodcast is { RefineReplay: true, Draft: { State: PodcastDraftState.Ready } d } p
                && d.PublishedRevision != d.Revision && p.OwnerId == _ownerId && !IsBroadcasting && !IsBusy);
        DeleteOriginalsCommand = new AsyncRelayCommand(DeleteOriginalsAsync,
            () => SelectedPodcast is { RefineReplay: true, OriginalsDeleted: false, Replay.State: PodcastReplayState.Ready } p
                && p.OwnerId == _ownerId && !IsBroadcasting && !IsBusy);
        _title = string.IsNullOrWhiteSpace(_api.Settings.PodcastDefaultTitle)
            ? DefaultLiveTitle
            : _api.Settings.PodcastDefaultTitle.Trim();
        _api.Settings.PodcastDefaultTitle = _title;
        _keepScreenOnDuringCapture = _api.Settings.PodcastKeepScreenOn;
        _blurPodcastBackground = _api.Settings.PodcastBlurBackground;
        _restoringPreferences = true;
        try
        {
            foreach (var device in _api.Settings.PodcastCameras) Cameras.Add(device);
            foreach (var device in _api.Settings.PodcastMicrophones) Microphones.Add(device);
            RestoreDeviceSelection();
        }
        finally { _restoringPreferences = false; }
        Preparation = new PodcastPreparationViewModel(this);
        Live = new PodcastLiveViewModel(this);
        Replays = new PodcastReplaysViewModel(this);
        OpenPreparationCommand = new AsyncRelayCommand(() => OpenSectionAsync(Preparation));
        OpenLiveCommand = new AsyncRelayCommand(() => OpenSectionAsync(Live));
        OpenReplaysCommand = new AsyncRelayCommand(() => OpenSectionAsync(Replays));
    }

    internal bool TryConsumeSectionNavigation()
    {
        var pending = _openingSection;
        _openingSection = false;
        return pending;
    }

    private async Task OpenSectionAsync(ViewModelBase section)
    {
        var app = Application.Current as App ?? throw new InvalidOperationException("Application indisponible.");
        _openingSection = true;
        try { await app.PushPageAsync(section); }
        finally { _openingSection = false; }
    }

    private void RestoreDeviceSelection()
    {
        SelectedCamera = Cameras.FirstOrDefault(d => d.Value == _api.Settings.PodcastCameraId)
            ?? Cameras.FirstOrDefault();
        SelectedMicrophone = Microphones.FirstOrDefault(d => d.Value == _api.Settings.PodcastMicrophoneId)
            ?? (Microphones.Count > 1 ? Microphones[1] : Microphones.FirstOrDefault());
    }

    private void SavePreferences()
    {
        try { _api.Settings.Save(); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Status = $"Preferences podcast appliquees, mais sauvegarde impossible : {ex.Message}";
        }
    }

    private void UpdateCommands()
    {
        RefreshCommand.NotifyCanExecuteChanged();
        DetectDevicesCommand.NotifyCanExecuteChanged();
        StartCommand.NotifyCanExecuteChanged();
        PreviewCommand.NotifyCanExecuteChanged();
        StopPreviewCommand.NotifyCanExecuteChanged();
        PrepareCommand.NotifyCanExecuteChanged();
        UpdatePlanCommand.NotifyCanExecuteChanged();
        NewPlanCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
        PlayCommand.NotifyCanExecuteChanged();
        FinishCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        EditVideoCommand.NotifyCanExecuteChanged();
        PublishDraftCommand.NotifyCanExecuteChanged();
        DeleteOriginalsCommand.NotifyCanExecuteChanged();
        ActivateObsCommand.NotifyCanExecuteChanged();
        DeactivateObsCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanNavigatePrevious));
    }

    public async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            var profileUrl = new Uri(new Uri(_api.Settings.ApiUrl.TrimEnd('/') + "/"), "account/me");
            var profile = await _api.CallAsync<Me>(HttpMethod.Get, profileUrl.AbsoluteUri);
            var ownerId = profile.UserId;
            if (_ownerId != ownerId) ClearObsCredentials();
            _ownerId = ownerId;
            _ownerName = profile.UserName;
            _ownerFullName = profile.FullName;
            OnPropertyChanged(nameof(OwnerDisplayName));
            OnPropertyChanged(nameof(OwnerAvatarUrl));
            var podcasts = await _client.ListAsync();
            Podcasts.Clear();
            foreach (var podcast in podcasts) Podcasts.Add(podcast);
            if (SelectedPodcast is { FlowId: not null } selected && selected.OwnerId == _ownerId)
            {
                var obs = await _client.ObsStatusAsync(selected.Id);
                ObsStatus = obs.Error ?? (obs.Enabled ? "Entree SRT activee. Le direct commence a la reception des premiers medias." : "Entree OBS desactivee.");
                if (!obs.Enabled) ClearObsCredentials(clearStatus: false);
            }
            Status = "Directs et replays reserves aux utilisateurs connectes.";
        }
        catch (Exception ex) { Status = $"Chargement impossible : {ex.Message}"; }
        finally { IsBusy = false; }
    }

    private async Task SavePlanAsync(bool update)
    {
        IsBusy = true;
        try
        {
            if (ScheduledDate == null || ScheduledTime == null || PlannedDurationMinutes != decimal.Truncate(PlannedDurationMinutes)
                || PlannedDurationMinutes is < 1 or > int.MaxValue)
                throw new InvalidOperationException("Choisissez un debut et une duree entiere positive en minutes.");
            var retentionDays = ValidRetentionDays();
            if (PublishAnnouncement && string.IsNullOrWhiteSpace(Announcement))
                throw new InvalidOperationException("Saisissez le texte de l'annonce publique ou desactivez sa publication.");
            var local = DateTime.SpecifyKind(ScheduledDate.Value.Date + ScheduledTime.Value, DateTimeKind.Unspecified);
            if (TimeZoneInfo.Local.IsInvalidTime(local) || TimeZoneInfo.Local.IsAmbiguousTime(local))
                throw new InvalidOperationException("Cette heure est inexistante ou ambigue lors du changement d'heure. Choisissez une autre heure.");
            var start = new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
            var plan = await _client.PrepareAsync(new PreparePodcastRequest
            {
                Title = Title, ScheduledStartAt = start,
                PlannedDurationMinutes = (int)PlannedDurationMinutes,
                PublicAnnouncement = PublishAnnouncement ? Announcement : null,
                RefineReplay = RefineReplay, RetentionDays = retentionDays, AudioOnly = AudioOnly
            }, update ? SelectedPodcast?.Id : null, _pageCancellation.Token);
            await RefreshAsync();
            SelectedPodcast = plan;
            Status = "Emission preparee. Debut et duree previsionnels : demarrage et arret manuels.";
        }
        catch (Exception ex) { Status = $"Preparation impossible : {ex.Message}"; }
        finally { IsBusy = false; }
    }

    private int ValidRetentionDays()
        => RetentionDays == decimal.Truncate(RetentionDays) && RetentionDays is >= 0 and <= PodcastRetention.MaxDays
            ? (int)RetentionDays
            : throw new InvalidOperationException($"Choisissez une conservation des originaux entiere, de 0 a {PodcastRetention.MaxDays} jours.");

    public async Task ActivateAsync()
    {
        _session.LogoutCompleted -= ClearObsOnLogout;
        _session.LogoutCompleted += ClearObsOnLogout;
        _restoringPreferences = true;
        try
        {
            KeepScreenOnDuringCapture = _api.Settings.PodcastKeepScreenOn;
            BlurPodcastBackground = _api.Settings.PodcastBlurBackground;
            Cameras.Clear();
            Microphones.Clear();
            foreach (var device in _api.Settings.PodcastCameras) Cameras.Add(device);
            foreach (var device in _api.Settings.PodcastMicrophones) Microphones.Add(device);
            RestoreDeviceSelection();
        }
        finally { _restoringPreferences = false; }
        if (_pageCancellation.IsCancellationRequested)
        {
            _pageCancellation.Dispose();
            _pageCancellation = new();
        }
        await RefreshAsync();
    }

    public async Task DeactivateAsync()
    {
        _session.LogoutCompleted -= ClearObsOnLogout;
        ClearObsCredentials();
        _pageCancellation.Cancel();
        await StopPreviewAsync();
        if (_broadcaster is not null) await StopAsync();
    }

    private void ClearObsOnLogout()
    {
        ClearObsCredentials();
        _ownerId = null;
        SelectedPodcast = null;
        UpdateCommands();
    }

    private void ClearObsCredentials(bool clearStatus = true)
    {
        ObsServerUrl = "";
        ObsStreamKey = "";
        _obsPodcastId = null;
        _obsVersion++;
        if (clearStatus) ObsStatus = "";
    }

    private async Task ActivateObsAsync()
    {
        IsBusy = true;
        try
        {
            var podcast = SelectedPodcast ?? throw new InvalidOperationException("Selectionnez une emission programmee.");
            var owner = _ownerId;
            ClearObsCredentials();
            var version = _obsVersion;
            var token = _pageCancellation.Token;
            var credentials = await _client.ActivateObsAsync(podcast.Id, token);
            token.ThrowIfCancellationRequested();
            if (_obsVersion != version || !_session.IsLoggedIn || _ownerId != owner || SelectedPodcast?.Id != podcast.Id)
                throw new InvalidOperationException("La session ou l'emission a change ; les identifiants OBS ne seront pas affiches.");
            _obsPodcastId = podcast.Id;
            ObsServerUrl = credentials.ServerUrl;
            ObsStreamKey = credentials.StreamKey;
            ObsStatus = $"Copiez l'URL SRT secrete dans OBS avant {credentials.ExpiresAt.ToLocalTime():g}, avec la cle de stream vide. Cette URL remplace la precedente.";
        }

        catch (Exception ex) { Status = $"Activation OBS impossible : {ex.Message}"; }
        finally { IsBusy = false; }
    }

    private async Task DeactivateObsAsync()
    {
        IsBusy = true;
        try
        {
            var podcast = SelectedPodcast ?? throw new InvalidOperationException("Selectionnez une emission.");
            await _client.DeactivateObsAsync(podcast.Id);
            ClearObsCredentials();
            ObsStatus = "Cle revoquee et diffuseur deconnecte. Le replay est finalise apres l'arret de la reception.";
            await RefreshAsync();
        }
        catch (Exception ex) { Status = $"Desactivation OBS impossible : {ex.Message}"; }
        finally { IsBusy = false; }
    }

    private void DetectDevices()
    {
        _restoringPreferences = true;
        try
        {
            Cameras.Clear();
            Microphones.Clear();
            if (Platform.GetPodcastCaptureDevices is { } getDevices)
            {
                var devices = getDevices();
                foreach (var item in devices.Cameras) Cameras.Add(item);
                foreach (var item in devices.Microphones) Microphones.Add(item);
            }
            else
            {
                Core.Initialize();
                using var vlc = CameraStreamer.CreatePreferredLibVlc();
                var capture = new CameraStreamer(vlc);
                foreach (var item in capture.GetCaptureDevices()) Cameras.Add(new(item.Key, item.Value));
                Microphones.Add(new("Sans microphone", ""));
                foreach (var item in capture.GetAudioCaptureDevices()) Microphones.Add(new(item.Key, item.Value));
            }
            RestoreDeviceSelection();
            _api.Settings.PodcastCameras = Cameras.ToArray();
            _api.Settings.PodcastMicrophones = Microphones.ToArray();
            if (SelectedCamera != null) _api.Settings.PodcastCameraId = SelectedCamera.Value;
            if (SelectedMicrophone != null) _api.Settings.PodcastMicrophoneId = SelectedMicrophone.Value;
            Status = Cameras.Count == 0 ? "Aucune camera detectee." : "Choisissez camera et microphone avant de demarrer.";
            SavePreferences();
        }
        catch (Exception ex) { Status = $"Detection impossible : {ex.Message}. Verifiez l'installation de LibVLC."; }
        finally { _restoringPreferences = false; }
    }

    private async Task StartPreviewAsync()
    {
        IsBusy = true;
        await _previewGate.WaitAsync();
        IPodcastCapture? capture = null;
        try
        {
            var ct = _pageCancellation.Token;
            ct.ThrowIfCancellationRequested();
            if (_previewCapture is not null) return;
            var camera = SelectedCamera?.Value ?? throw new InvalidOperationException("Choisissez une camera.");
            var previewFactory = BlurPodcastBackground && OperatingSystem.IsAndroid()
                ? Platform.CreateBlurredPodcastPreviewAsync
                    ?? throw new InvalidOperationException("Le flou d'arriere-plan n'est pas disponible sur cet appareil.")
                : Platform.CreatePodcastPreviewAsync;
            capture = previewFactory is { } createPreview
                ? await createPreview(camera, ct)
                : new LibVlcPodcastCapture(
                    vlc => new CameraStreamer(vlc).CreateCaptureMedia(camera, null), null, preview: true);
            ct.ThrowIfCancellationRequested();
            if (!_session.IsLoggedIn) throw new InvalidOperationException("La session a ete deconnectee.");
            if (capture.Preview is null) throw new InvalidOperationException("Apercu camera indisponible.");
            _previewCapture = capture;
            CapturePreview = capture.Preview;
            _session.LogoutCompleted += OnLogout;
            UpdatePreviewState();
            Status = "Previsualisation locale uniquement : aucune emission, aucun enregistrement, microphone inactif.";
            _ = ObservePreviewAsync(capture);
            capture = null;
        }
        catch (Exception ex) { Status = $"Previsualisation impossible : {ex.Message}"; }
        finally
        {
            try { if (capture is not null) await capture.DisposeAsync(); }
            catch (Exception ex) { Status += $" Nettoyage : {ex.Message}"; }
            _previewGate.Release();
            IsBusy = false;
        }
    }

    private void UpdatePreviewState()
    {
        OnPropertyChanged(nameof(IsPreviewing));
        OnPropertyChanged(nameof(IsCapturing));
        OnPropertyChanged(nameof(CanChangePodcastBackgroundBlur));
        UpdateScreenAwake();
        UpdateCommands();
    }

    private async Task ObservePreviewAsync(IPodcastCapture capture)
    {
        string? failure = null;
        try { await capture.Completion; }
        catch (Exception ex) { failure = ex.Message; }
        await StopPreviewAsync(capture, failure);
    }

    private async Task<bool> StopPreviewAsync(IPodcastCapture? expected = null, string? failure = null)
    {
        await _previewGate.WaitAsync();
        try
        {
            if (_previewCapture is not { } capture || (expected is not null && expected != capture)) return true;
            _previewCapture = null;
            CapturePreview = null;
            _session.LogoutCompleted -= OnLogout;
            try { await capture.DisposeAsync(); }
            finally { UpdatePreviewState(); }
            Status = failure is null ? "Previsualisation arretee." : $"Previsualisation interrompue : {failure}";
            return true;
        }
        catch (Exception ex)
        {
            Status = $"Arret de la previsualisation impossible : {ex.Message}";
            return false;
        }
        finally { _previewGate.Release(); }
    }

    private async Task StartAsync()
    {
        IsBusy = true;
        try
        {
            if (!await StopPreviewAsync())
                throw new InvalidOperationException("Impossible de liberer la camera de previsualisation.");
            _pageCancellation.Token.ThrowIfCancellationRequested();
            var camera = SelectedCamera?.Value;
            var audioOnly = AudioOnly || camera is null;
            if (audioOnly != AudioOnly) AudioOnly = true;
            var title = string.IsNullOrWhiteSpace(Title)
                ? (_api.Settings.PodcastDefaultTitle is { } saved && !string.IsNullOrWhiteSpace(saved)
                    ? saved.Trim()
                    : DefaultLiveTitle)
                : Title.Trim();
            if (Title != title)
                Title = title;
            _api.Settings.PodcastDefaultTitle = title;
            SavePreferences();
            Guid? plannedId = SelectedPodcast is { State: PodcastState.Planned } planned &&
                planned.OwnerId == _ownerId
                    ? planned.Id
                    : null;
            if (!plannedId.HasValue) SelectedPodcast = null;
            var request = new CreatePodcastRequest
            {
                Title = title, RefineReplay = RefineReplay,
                RetentionDays = ValidRetentionDays(), AudioOnly = audioOnly
            };
            var microphone = string.IsNullOrWhiteSpace(SelectedMicrophone?.Value) ? null : SelectedMicrophone.Value;
            if (!audioOnly && Platform.RequestPodcastPermissionsAsync is { } requestPermissions)
                await requestPermissions(microphone, _pageCancellation.Token);
            if (audioOnly)
            {
                if (microphone is null) throw new InvalidOperationException("Choisissez un microphone.");
                _audioAvatarPath = await PrepareAudioAvatarAsync(_pageCancellation.Token);
                var captureFactory = Platform.CreateAudioPodcastCaptureAsync;
                _broadcaster = captureFactory is { } createAudioCapture
                    ? await PodcastBroadcaster.StartAsync(_client, request,
                        (directory, ct) => createAudioCapture(_audioAvatarPath, microphone, directory, ct),
                        _pageCancellation.Token, plannedId)
                    : await PodcastBroadcaster.StartAudioAsync(
                        _client, request, _audioAvatarPath, microphone, _pageCancellation.Token, plannedId);
            }
            else
            {
                var captureFactory = BlurPodcastBackground && OperatingSystem.IsAndroid()
                    ? Platform.CreateBlurredPodcastCaptureAsync
                        ?? throw new InvalidOperationException("Le flou d'arriere-plan n'est pas disponible sur cet appareil.")
                    : Platform.CreatePodcastCaptureAsync;
                _broadcaster = captureFactory is { } createCapture
                    ? await PodcastBroadcaster.StartAsync(_client, request,
                        (directory, ct) => createCapture(camera!, microphone, directory, ct),
                        _pageCancellation.Token, plannedId)
                    : await PodcastBroadcaster.StartAsync(
                        _client, request, camera!, microphone, _pageCancellation.Token, plannedId);
            }
            _broadcaster.Progress += OnProgress;
            CapturePreview = _broadcaster.Preview;
            _session.LogoutCompleted += OnLogout;
            IsBroadcasting = true;
            Status = "Capture en cours ; attente du premier segment HLS.";
            _ = ObserveAsync(_broadcaster);
        }
        catch (Exception ex)
        {
            Status = $"Demarrage impossible : {ex.Message}";
            DeleteAudioAvatar();
        }
        finally { IsBusy = false; }
    }

    private async Task<string> PrepareAudioAvatarAsync(CancellationToken ct)
    {
        var avatar = await ImageHelper.LoadFromWeb(new Uri(OwnerAvatarUrl), ct);
        if (avatar is null && !string.IsNullOrWhiteSpace(_ownerName))
        {
            var defaultUri = new Uri(new Uri(_api.Settings.Authentication.Authority.TrimEnd('/') + "/"),
                "images/Users/icon_user.png");
            avatar = await ImageHelper.LoadFromWeb(defaultUri, ct);
        }
        using (avatar)
        {
            if (avatar is null)
                throw new InvalidOperationException("L'avatar et l'image utilisateur par defaut sont indisponibles.");
            var path = Path.Combine(Path.GetTempPath(), $"postit-podcast-avatar-{Guid.NewGuid():N}.png");
            try
            {
                using var scaled = avatar.CreateScaledBitmap(new PixelSize(640, 640), BitmapInterpolationMode.HighQuality);
                await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                scaled.Save(file, PngBitmapEncoderOptions.Default);
                return path;
            }
            catch
            {
                if (File.Exists(path)) File.Delete(path);
                throw;
            }
        }
    }

    private void DeleteAudioAvatar()
    {
        if (_audioAvatarPath is null) return;
        try
        {
            if (File.Exists(_audioAvatarPath)) File.Delete(_audioAvatarPath);
        }
        catch (IOException ex) { Status += $" Nettoyage de l'avatar impossible : {ex.Message}"; }
        catch (UnauthorizedAccessException ex) { Status += $" Nettoyage de l'avatar impossible : {ex.Message}"; }
        finally { _audioAvatarPath = null; }
    }

    private void OnProgress(PodcastResponse podcast)
        => Dispatcher.UIThread.Post(() =>
        {
            if (_broadcaster?.Podcast.Id == podcast.Id)
                Status = $"En direct : {podcast.SegmentCount} segments, {podcast.DurationSeconds:0} s envoyees.";
        });

    private async Task ObserveAsync(PodcastBroadcaster broadcaster)
    {
        try
        {
            await broadcaster.Completion;
            Status = broadcaster.Podcast.SegmentCount > 0
                ? "Direct termine. Le replay est disponible."
                : "Direct termine sans segment recu : aucun replay a lire.";
        }
        catch (Exception ex)
        {
            Status = $"Diffusion interrompue : {ex.Message}. Les segments recus restent disponibles ; les segments non envoyes sont conserves localement.";
        }
        finally
        {
            CapturePreview = null;
            broadcaster.Progress -= OnProgress;
            _session.LogoutCompleted -= OnLogout;
            try { await broadcaster.DisposeAsync(); }
            catch (Exception ex) { Status += $" Nettoyage : {ex.Message}"; }
            _broadcaster = null;
            IsBroadcasting = false;
            DeleteAudioAvatar();
        }
    }

    public async Task StopAsync()
    {
        IsBusy = true;
        try
        {
            if (_broadcaster is not null) await _broadcaster.StopAsync();
        }
        catch (Exception ex) { Status = $"Arret du direct : {ex.Message}"; }
        finally { IsBusy = false; }
    }

    private async void OnLogout()
    {
        // Releasing capture is required even after the HTTP credentials have been cleared.
        await StopPreviewAsync();
        await StopAsync();
    }

    private async Task PlayAsync()
    {
        try
        {
            var podcast = SelectedPodcast ?? throw new InvalidOperationException("Selectionnez un podcast.");
            if (PodcastPlayback.Choose(podcast) is { Source: PodcastPlaybackSource.Unavailable } unavailable)
                throw new InvalidOperationException(unavailable.Message);
            var app = Application.Current as App ?? throw new InvalidOperationException("Application indisponible.");
            var manifestUrl = new Uri(new Uri(_api.Settings.ApiUrl.TrimEnd('/') + "/"), $"podcasts/{podcast.Id}/index.m3u8");
            var catalogueUrl = new Uri(new Uri(_api.Settings.Authentication.Authority.TrimEnd('/') + "/"), "Podcast");
            if (Platform.IsPodcastPlaybackExternal)
            {
                var topLevel = TopLevel.GetTopLevel(app.View)
                    ?? throw new InvalidOperationException("Fenetre de lecture indisponible.");
                if (!await topLevel.Launcher.LaunchUriAsync(catalogueUrl))
                    throw new InvalidOperationException("Impossible d'ouvrir le catalogue des podcasts.");
                return;
            }
            await app.PushPageAsync(new VideoPageViewModel(manifestUrl, "application/vnd.apple.mpegurl", catalogueUrl)
            {
                PodcastClient = _client, Podcast = podcast
            });
        }
        catch (Exception ex) { Status = $"Lecture impossible : {ex.Message}"; }
    }

    private async Task FinishAsync()
    {
        IsBusy = true;
        try
        {
            var podcast = SelectedPodcast ?? throw new InvalidOperationException("Selectionnez un podcast.");
            await _client.CompleteAsync(podcast.Id);
            await RefreshAsync();
        }
        catch (Exception ex) { Status = $"Finalisation impossible : {ex.Message}"; }
        finally { IsBusy = false; }
    }

    private async Task DeleteAsync()
    {
        IsBusy = true;
        try
        {
            var podcast = SelectedPodcast ?? throw new InvalidOperationException("Selectionnez un podcast.");
            await _client.DeleteAsync(podcast.Id);
            SelectedPodcast = null;
            await RefreshAsync();
        }
        catch (Exception ex) { Status = $"Suppression impossible : {ex.Message}"; }
        finally { IsBusy = false; }
    }

    private async Task EditVideoAsync()
    {
        var podcast = SelectedPodcast ?? throw new InvalidOperationException("Selectionnez un podcast.");
        if (podcast.Draft is { State: PodcastDraftState.Ready, SourceBytes: > 0 }
            && !podcast.OriginalsDeleted)
        {
            await OpenVideoEditorAsync(podcast);
            return;
        }

        PodcastResponse initialized;
        IsBusy = true;
        try
        {
            initialized = await _client.InitializeEditorAsync(podcast.Id, _pageCancellation.Token);
            SelectedPodcast = initialized;
            Status = initialized.Draft is { State: PodcastDraftState.Ready, SourceBytes: > 0 }
                ? "Source video prete : vous pouvez ouvrir l'editeur."
                : "Preparation de la source video demandee. L'edition sera disponible quand elle sera prete.";
        }
        catch (Exception ex)
        {
            Status = $"Ouverture de l'edition video impossible : {ex.Message}";
            return;
        }
        finally
        {
            IsBusy = false;
        }

        if (initialized.Draft is { State: PodcastDraftState.Ready, SourceBytes: > 0 }
            && !initialized.OriginalsDeleted)
            await OpenVideoEditorAsync(initialized);
    }

    private bool CanEditVideo() => CanEditVideo(SelectedPodcast, _ownerId);

    internal static bool CanEditVideo(PodcastResponse? podcast, string? ownerId)
    {
        if (!Platform.IsPodcastVideoEditingSupported
            || podcast is null
            || podcast.OwnerId != ownerId
            || podcast.State is PodcastState.Planned or PodcastState.Live)
            return false;
        if (podcast.Draft is { State: PodcastDraftState.Preparing or PodcastDraftState.Publishing })
            return false;
        if (podcast.Draft is { State: PodcastDraftState.Ready, SourceBytes: > 0 }
            && !podcast.OriginalsDeleted)
            return true;
        return podcast.SegmentCount > 0
            || podcast.Replay is { State: PodcastReplayState.Ready, Bytes: > 0 };
    }

    private async Task PublishDraftAsync()
    {
        IsBusy = true;
        try
        {
            var podcast = SelectedPodcast ?? throw new InvalidOperationException("Selectionnez un podcast.");
            var draft = podcast.Draft ?? throw new InvalidOperationException("Aucun brouillon a publier.");
            await _client.PublishDraftAsync(podcast.Id, draft.Revision, _pageCancellation.Token);
            await RefreshSelectionAsync(podcast.Id);
            Status = "Publication du replay demandee ; le MP4 sera visible une fois prepare.";
        }
        catch (Exception ex) { Status = $"Publication impossible : {ex.Message}"; }
        finally { IsBusy = false; }
    }

    private async Task OpenVideoEditorAsync(PodcastResponse podcast)
    {
        try
        {
            var app = Application.Current as App ?? throw new InvalidOperationException("Application indisponible.");
            await app.PushPageAsync(new PodcastVideoEditorViewModel(_client, podcast));
        }
        catch (Exception ex)
        {
            Status = $"Ouverture de l'editeur impossible : {ex.Message}";
        }
    }

    private async Task DeleteOriginalsAsync()
    {
        IsBusy = true;
        try
        {
            var podcast = SelectedPodcast ?? throw new InvalidOperationException("Selectionnez un podcast.");
            await _client.DeleteOriginalsAsync(podcast.Id, _pageCancellation.Token);
            await RefreshSelectionAsync(podcast.Id);
            Status = "Originaux et brouillon supprimes ; le MP4 publie reste disponible.";
        }
        catch (Exception ex) { Status = $"Suppression des originaux impossible : {ex.Message}"; }
        finally { IsBusy = false; }
    }

    private async Task RefreshSelectionAsync(Guid id)
    {
        await RefreshAsync();
        IsBusy = true;
        SelectedPodcast = Podcasts.FirstOrDefault(p => p.Id == id);
    }
}
