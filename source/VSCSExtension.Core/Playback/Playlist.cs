using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Playback.Audio;

namespace VSCSExtension.Core.Playback;

/// <summary>
/// Replays the recordings, transmissions and line calls, one at a time. A recording played continuously carries on into
/// the next newer recording when it ends.
/// </summary>
/// <remarks>Thread-safe: the UIs' commands arrive on the web server's threads.</remarks>
public sealed class Playlist
{
    readonly RecordingLane transmissions, lineCalls;
    readonly ILogger logger;
    readonly object sync = new();
    bool continuous;

    public Playlist(RecordingLane transmissions, RecordingLane lineCalls, ILogger logger)
    {
        this.transmissions = transmissions;
        this.lineCalls = lineCalls;
        this.logger = logger;
        transmissions.Player.Finished += OnFinished;
        lineCalls.Player.Finished += OnFinished;

        // Only one replay at a time, so it is always clear what you are hearing
        transmissions.Player.PlaybackStarted += (_, _) => lineCalls.Player.Stop();
        lineCalls.Player.PlaybackStarted += (_, _) => transmissions.Player.Stop();
    }

    /// <summary>Transmissions and line calls together, newest first.</summary>
    public List<Clip> Items() =>
        transmissions.Store.Snapshot().Concat(lineCalls.Store.Snapshot()).OrderByDescending(c => c.EndUtc).ToList();

    /// <summary>The recording playing (or paused) carries on into the next newer recording when it ends.</summary>
    public bool Continuous
    {
        get
        {
            lock (sync) return continuous && ActivePlayer() is not null;
        }
    }

    /// <summary>The player playing or paused, or null if neither is.</summary>
    public ReplayPlayer? ActivePlayer() =>
        transmissions.Player.IsPlaying ? transmissions.Player
        : lineCalls.Player.IsPlaying ? lineCalls.Player
        : null;

    /// <summary>Plays <paramref name="clip"/> from the start, instead of any recording playing.</summary>
    public void Play(Clip clip, bool continuously)
    {
        lock (sync) PlayNow(clip, continuously);
    }

    /// <summary>
    /// Plays the newest recording in <paramref name="lane"/> with something to play that isn't the controller's own.
    /// Does nothing if there is none.
    /// </summary>
    public void PlayLatest(RecordingLane lane)
    {
        var latest = lane.Store.Snapshot().FirstOrDefault(c => !c.IsOwn && c.IsPlayable);
        if (latest is null) return;
        lock (sync) PlayNow(latest, false);
    }

    /// <summary>Holds the recording playing where it is. Does nothing if nothing is playing.</summary>
    public void Pause() => ActivePlayer()?.Pause();

    /// <summary>Carries on with the paused recording. Does nothing if nothing is paused.</summary>
    public void Resume() => ActivePlayer()?.Resume();

    public void Stop()
    {
        lock (sync) continuous = false;
        transmissions.Player.Stop();
        lineCalls.Player.Stop();
    }

    // Call under sync. Starting one player stops the other.
    void PlayNow(Clip clip, bool continuously)
    {
        if (!clip.IsPlayable) return;
        continuous = continuously;
        (clip.IsCoord ? lineCalls : transmissions).Player.Play(clip);
    }

    // On the audio thread: decoding the next recording is too slow to do there
    void OnFinished(object? sender, Clip finished)
    {
        bool carryOn;
        lock (sync) carryOn = continuous;
        if (!carryOn) return;

        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                lock (sync)
                {
                    // Something else started meanwhile, or continuous play was turned off
                    if (!continuous || ActivePlayer() is not null) return;
                    var items = Items();
                    var at = items.IndexOf(finished);
                    var next = at - 1;
                    while (next >= 0 && !items[next].IsPlayable) next--;
                    if (at < 0 || next < 0)
                    {
                        continuous = false;
                        return;
                    }

                    PlayNow(items[next], true);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning("continuous play failed: {Error}", ex.GetType().Name);
            }
        });
    }
}
