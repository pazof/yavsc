using LibVLCSharp.Shared;

namespace PostIt.Services;

public static class ReplayPlayback
{
    public static bool PlayOrRestart(MediaPlayer player)
    {
        var restart = ReplayControlsState.ShouldRestart(
            player.Time,
            player.Length,
            player.State == VLCState.Ended);
        if (restart) player.Stop();
        var playing = player.Play();
        if (restart && playing && player.IsSeekable) player.Time = 0;
        return playing;
    }
}
