using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PostIt.Services;

namespace PostIt.ViewModels;

/// <summary>A mark of the original source timeline, with its local private thumbnail.</summary>
public sealed partial class ReplayMarkItem(long timeMs) : ObservableObject
{
    public long TimeMs { get; } = timeMs;
    public string Time => ReplayControlsState.FormatPreciseTime(TimeMs);

    [ObservableProperty]
    public partial Bitmap? Thumbnail { get; set; }

    /// <summary>The mark lies in a removed range and will be dropped on save.</summary>
    [ObservableProperty]
    public partial bool IsRemoved { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Optional title; a named mark is published as a chapter.</summary>
    [ObservableProperty]
    public partial string? Title { get; set; }
}

public sealed record ReplayRangeItem(long StartMs, long EndMs)
{
    public string Label => $"{ReplayControlsState.FormatPreciseTime(StartMs)} → "
        + $"{ReplayControlsState.FormatPreciseTime(EndMs)} "
        + $"({ReplayControlsState.FormatPreciseTime(EndMs - StartMs)})";
}
