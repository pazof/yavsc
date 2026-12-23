using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using LibVLCSharp.Shared;
using PostIt.Services;

namespace PostIt.Controls;

public partial class ReplayControls : UserControl, IReplayMarksOverlay
{
    private readonly ReplayControlsState _state = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private MediaPlayer? _player;
    private bool _updating;
    private IReadOnlyList<ReplayTimelineMark> _marks = Array.Empty<ReplayTimelineMark>();
    private long _marksDurationMs;
    public bool KeepControlsVisible { get; set; }

    public ReplayControls()
    {
        InitializeComponent();
        _timer.Tick += Update;
        _previewTimer.Tick += (_, _) => ApplyPreview();
        PointerMoved += (_, _) => _state.Show();
        PointerPressed += (_, _) => _state.Show();
        KeyDown += (_, _) => _state.Show();
        PositionSlider.AddHandler(PointerPressedEvent, BeginSeek, RoutingStrategies.Tunnel);
        PositionSlider.AddHandler(PointerReleasedEvent, EndSeek, RoutingStrategies.Bubble, handledEventsToo: true);
        PositionSlider.PointerCaptureLost += (_, _) =>
        {
            if (_state.IsInteracting) CommitSeek();
        };
        MarkerOverlay.SizeChanged += (_, _) => RenderMarks();
    }

    internal ReplayControls(bool replay) : this()
    {
        PositionSlider.IsVisible = replay;
        TimeLabel.IsVisible = replay;
    }

    public ReplayControls(MediaPlayer player) : this(player, replay: true) { }

    public ReplayControls(MediaPlayer player, bool replay) : this(replay) => _player = player;

    public event Action? PlaybackFailed;

    public void SetMarks(IReadOnlyList<ReplayTimelineMark> marks, long durationMs)
    {
        _marks = marks?.ToArray() ?? Array.Empty<ReplayTimelineMark>();
        _marksDurationMs = Math.Max(0, durationMs);
        RenderMarks();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _state.Show();
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer.Stop();
        _previewTimer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    private void Update(object? sender, EventArgs e)
    {
        if (_player is not { } player) return;
        var duration = Math.Max(0, player.Length);
        var position = Math.Max(0, player.Time);
        ControlBar.IsVisible = KeepControlsVisible
            || _state.IsVisible(player.IsPlaying, ControlBar.IsKeyboardFocusWithin);
        ToggleButton.Content = player.IsPlaying ? "Pause" : "Lire";
        PositionSlider.IsEnabled = duration > 0 && player.IsSeekable;
        _updating = true;
        PositionSlider.Maximum = Math.Max(1, duration);
        if (!_state.IsInteracting) PositionSlider.Value = Math.Min(position, duration);
        _updating = false;
        TimeLabel.Text = $"{ReplayControlsState.FormatTime(_state.IsInteracting ? (long)PositionSlider.Value : position)} / {ReplayControlsState.FormatTime(duration)}";
    }

    private void BeginSeek(object? sender, PointerPressedEventArgs e)
    {
        _state.IsInteracting = true;
        _state.Show();
        _previewTimer.Start();
    }

    private void EndSeek(object? sender, PointerReleasedEventArgs e) => CommitSeek();

    private void ApplyPreview()
    {
        if (_player is { IsSeekable: true } player && _state.TryTakePreview(out var time))
            player.Time = time;
    }

    private void CommitSeek()
    {
        _previewTimer.Stop();
        _state.EndPreview();
        if (_player is { IsSeekable: true } player) player.Time = (long)PositionSlider.Value;
        _state.IsInteracting = false;
        _state.Show();
    }

    private void Position_Changed(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_updating) return;
        if (_state.IsInteracting) _state.RequestPreview((long)e.NewValue);
        else CommitSeek();
    }

    private void Toggle_Click(object? sender, RoutedEventArgs e)
    {
        if (_player is not { } player) return;
        if (player.IsPlaying) player.Pause();
        else if (!ReplayPlayback.PlayOrRestart(player)) PlaybackFailed?.Invoke();
        _state.Show();
    }

    private void RenderMarks()
    {
        MarkerOverlay.Children.Clear();
        var width = MarkerOverlay.Bounds.Width;
        if (width <= 0 || _marksDurationMs <= 0) return;
        var height = Math.Max(12, MarkerOverlay.Bounds.Height - 4);
        foreach (var mark in _marks)
        {
            var progress = Math.Clamp(mark.TimeMs / (double)_marksDurationMs, 0, 1);
            var marker = new Border
            {
                Width = mark.IsSelected ? 4 : 2,
                Height = mark.IsSelected ? height + 2 : height,
                CornerRadius = new CornerRadius(1),
                Background = new SolidColorBrush(mark.IsRemoved
                    ? Colors.OrangeRed
                    : mark.IsSelected ? Colors.Lime : Colors.White),
                Opacity = mark.IsRemoved ? 0.75 : 0.95
            };
            ToolTip.SetTip(marker, string.IsNullOrWhiteSpace(mark.Title)
                ? ReplayControlsState.FormatPreciseTime(mark.TimeMs)
                : $"{ReplayControlsState.FormatPreciseTime(mark.TimeMs)}  {mark.Title}");
            Canvas.SetLeft(marker, Math.Clamp(progress * width - marker.Width / 2, 0, Math.Max(0, width - marker.Width)));
            Canvas.SetTop(marker, (MarkerOverlay.Bounds.Height - marker.Height) / 2);
            MarkerOverlay.Children.Add(marker);
        }
    }
}
