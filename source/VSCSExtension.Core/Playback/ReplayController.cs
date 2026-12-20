using VSCSExtension.Core.Playback.Audio;


namespace VSCSExtension.Core.Playback;

/// <summary>
/// What a replay key does (SAY AGAIN and Replay Last for frequency calls, Replay Coord for line calls): plays the most
/// recent call heard (your own transmissions are skipped, since the key is for working out what someone else said).
/// Pressing again pauses it, and again carries on. Once it has finished, the next press plays the most recent call from
/// the start, which is a newer one if one has come in. Older calls are on the PLAY BACK page.
/// </summary>
public sealed class ReplayController(ClipStore store, ReplayPlayer player)
{
    readonly object sync = new();

    public ReplayPlayer Player => player;

    /// <summary>The call the key would play now: the newest that isn't only you, or null.</summary>
    // Newest first; silent line calls have nothing to play
    public Clip? Latest() => store.Snapshot().FirstOrDefault(c => !c.IsOwn && c.IsPlayable);

    /// <summary>
    /// Pauses the playing call, resumes a paused one, or plays/restarts the most recent call.
    /// Returns the affected call, or null if there is none.
    /// </summary>
    public Clip? Press()
    {
        lock (sync)
        {
            if (player.IsPlaying && !player.IsPaused)
            {
                var current = player.PlayingClip;
                player.Pause();
                return current;
            }

            if (player.IsPaused)
            {
                var current = player.PlayingClip;
                player.Resume();
                return current;
            }

            var clip = Latest();
            if (clip is not null) player.Play(clip);
            return clip;
        }
    }

    /// <summary>Plays a particular call (from the PLAY BACK page).</summary>
    public void Play(Clip clip)
    {
        lock (sync) player.Play(clip);
    }

    public void Stop() => player.Stop();
}
