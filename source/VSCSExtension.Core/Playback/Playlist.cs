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
    readonly ClipStore store, coordStore;
    readonly ReplayPlayer player, coordPlayer;
    readonly ILogger logger;
    readonly object sync = new();
    bool continuous;

    public Playlist(ClipStore store, ReplayPlayer player, ClipStore coordStore, ReplayPlayer coordPlayer, ILogger logger)
    {
        this.store = store;
        this.player = player;
        this.coordStore = coordStore;
        this.coordPlayer = coordPlayer;
        this.logger = logger;
        player.Finished += OnFinished;
        coordPlayer.Finished += OnFinished;
    }

    /// <summary>Transmissions and line calls together, newest first.</summary>
    public List<Clip> Items() =>
        store.Snapshot().Concat(coordStore.Snapshot()).OrderByDescending(c => c.EndUtc).ToList();

    /// <summary>The recording playing (or paused) carries on into the next newer recording when it ends.</summary>
    public bool Continuous
    {
        get
        {
            lock (sync) return continuous && ActivePlayer() is not null;
        }
    }

    ReplayPlayer? ActivePlayer() =>
        player.IsPlaying ? player
        : coordPlayer.IsPlaying ? coordPlayer
        : null;

    /// <summary>Plays <paramref name="clip"/> from the start, instead of any recording playing.</summary>
    public void Play(Clip clip, bool continuously)
    {
        lock (sync) PlayNow(clip, continuously);
    }

    /// <summary>
    /// Plays the newest transmission, or line call, with something to play that isn't the controller's own. Does
    /// nothing if there is none.
    /// </summary>
    public void PlayLatest(bool coord)
    {
        var latest = (coord ? coordStore : store).Snapshot().FirstOrDefault(c => !c.IsOwn && c.IsPlayable);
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
        player.Stop();
        coordPlayer.Stop();
    }

    // Call under sync. Starting one player stops the other.
    void PlayNow(Clip clip, bool continuously)
    {
        if (!clip.IsPlayable) return;
        continuous = continuously;
        (clip.IsCoord ? coordPlayer : player).Play(clip);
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
