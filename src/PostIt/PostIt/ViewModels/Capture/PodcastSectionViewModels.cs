using System;
using System.Collections.ObjectModel;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using PostIt.Services;
using Yavsc.Abstract.Streaming;

namespace PostIt.ViewModels;

public abstract class PodcastSectionViewModel : ViewModelBase
{
    protected PodcastSectionViewModel(PodcastsPageViewModel owner)
    {
        Owner = owner;
        Owner.PropertyChanged += (_, e) => OnPropertyChanged(e.PropertyName);
    }

    protected PodcastsPageViewModel Owner { get; }

    public string Status => Owner.Status;
    public override bool CanNavigateNext { get => false; protected set { } }
    public override bool CanNavigatePrevious { get => Owner.CanNavigatePrevious; protected set { } }
}

public sealed class PodcastPreparationViewModel(PodcastsPageViewModel owner) : PodcastSectionViewModel(owner)
{
    public string Title { get => Owner.Title; set => Owner.Title = value; }
    public DateTimeOffset? ScheduledDate { get => Owner.ScheduledDate; set => Owner.ScheduledDate = value; }
    public TimeSpan? ScheduledTime { get => Owner.ScheduledTime; set => Owner.ScheduledTime = value; }
    public decimal PlannedDurationMinutes { get => Owner.PlannedDurationMinutes; set => Owner.PlannedDurationMinutes = value; }
    public bool PublishAnnouncement { get => Owner.PublishAnnouncement; set => Owner.PublishAnnouncement = value; }
    public string Announcement { get => Owner.Announcement; set => Owner.Announcement = value; }
    public bool RefineReplay { get => Owner.RefineReplay; set => Owner.RefineReplay = value; }
    public decimal RetentionDays { get => Owner.RetentionDays; set => Owner.RetentionDays = value; }
    public bool AudioOnly { get => Owner.AudioOnly; set => Owner.AudioOnly = value; }
    public int MaxRetentionDays => Owner.MaxRetentionDays;
    public bool IsBroadcasting => Owner.IsBroadcasting;
    public IAsyncRelayCommand PrepareCommand => Owner.PrepareCommand;
    public IAsyncRelayCommand UpdatePlanCommand => Owner.UpdatePlanCommand;
    public IRelayCommand NewPlanCommand => Owner.NewPlanCommand;
}

public sealed class PodcastLiveViewModel(PodcastsPageViewModel owner) : PodcastSectionViewModel(owner)
{
    public string Title { get => Owner.Title; set => Owner.Title = value; }
    public bool IsBroadcasting => Owner.IsBroadcasting;
    public bool IsCapturing => Owner.IsCapturing;
    public bool HasCapturePreview => Owner.HasCapturePreview;
    public bool AudioOnly { get => Owner.AudioOnly; set => Owner.AudioOnly = value; }
    public string OwnerDisplayName => Owner.OwnerDisplayName;
    public string OwnerAvatarUrl => Owner.OwnerAvatarUrl;
    public bool CanBroadcast => Owner.CanBroadcast;
    public bool SupportsPodcastBackgroundBlur => Owner.SupportsPodcastBackgroundBlur;
    public bool CanChangePodcastBackgroundBlur => Owner.CanChangePodcastBackgroundBlur;
    public bool BlurPodcastBackground { get => Owner.BlurPodcastBackground; set => Owner.BlurPodcastBackground = value; }
    public bool SupportsCaptureScreenAwake => Owner.SupportsCaptureScreenAwake;
    public bool KeepScreenOnDuringCapture
    {
        get => Owner.KeepScreenOnDuringCapture;
        set => Owner.KeepScreenOnDuringCapture = value;
    }
    public Control? CapturePreview => Owner.CapturePreview;
    public ObservableCollection<CaptureDevice> Cameras => Owner.Cameras;
    public ObservableCollection<CaptureDevice> Microphones => Owner.Microphones;
    public CaptureDevice? SelectedCamera { get => Owner.SelectedCamera; set => Owner.SelectedCamera = value; }
    public CaptureDevice? SelectedMicrophone { get => Owner.SelectedMicrophone; set => Owner.SelectedMicrophone = value; }
    public string ObsServerUrl => Owner.ObsServerUrl;
    public string ObsStatus => Owner.ObsStatus;
    public IRelayCommand DetectDevicesCommand => Owner.DetectDevicesCommand;
    public IAsyncRelayCommand PreviewCommand => Owner.PreviewCommand;
    public IAsyncRelayCommand StopPreviewCommand => Owner.StopPreviewCommand;
    public IAsyncRelayCommand StartCommand => Owner.StartCommand;
    public IAsyncRelayCommand StopCommand => Owner.StopCommand;
    public IAsyncRelayCommand ActivateObsCommand => Owner.ActivateObsCommand;
    public IAsyncRelayCommand DeactivateObsCommand => Owner.DeactivateObsCommand;
}

public sealed class PodcastReplaysViewModel(PodcastsPageViewModel owner) : PodcastSectionViewModel(owner)
{
    public ObservableCollection<PodcastResponse> Podcasts => Owner.Podcasts;
    public PodcastResponse? SelectedPodcast { get => Owner.SelectedPodcast; set => Owner.SelectedPodcast = value; }
    public bool HasDraftSummary => Owner.HasDraftSummary;
    public string DraftSummary => Owner.DraftSummary;
    public IAsyncRelayCommand RefreshCommand => Owner.RefreshCommand;
    public IAsyncRelayCommand PlayCommand => Owner.PlayCommand;
    public IAsyncRelayCommand FinishCommand => Owner.FinishCommand;
    public IAsyncRelayCommand DeleteCommand => Owner.DeleteCommand;
    public IAsyncRelayCommand EditVideoCommand => Owner.EditVideoCommand;
    public IAsyncRelayCommand PublishDraftCommand => Owner.PublishDraftCommand;
    public IAsyncRelayCommand DeleteOriginalsCommand => Owner.DeleteOriginalsCommand;
}
