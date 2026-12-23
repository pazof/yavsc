using System.Collections.Generic;

namespace PostIt.Services;

public readonly record struct ReplayTimelineMark(
    long TimeMs,
    string? Title,
    bool IsRemoved,
    bool IsSelected);

public interface IReplayMarksOverlay
{
    void SetMarks(IReadOnlyList<ReplayTimelineMark> marks, long durationMs);
}
