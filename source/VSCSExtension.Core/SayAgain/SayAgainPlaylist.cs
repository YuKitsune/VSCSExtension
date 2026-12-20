using VSCSExtension.Core.SayAgain.Audio;

namespace VSCSExtension.Core.SayAgain;

/// <summary>
/// What the PLAY BACK page's keys do: frequency and coord calls in one list, newest first (the list's order).
/// Previous steps down the list (older), Next steps up it (newer), Play/Pause pauses or carries on. A call that
/// finishes just stops, unless it was started with continuous play, which carries on into the next newer call.
/// The replay keys are separate (see <see cref="ReplayController"/>).
/// </summary>
/// <remarks>Thread-safe: the web UI's commands arrive on the web server's threads.</remarks>
public sealed class SayAgainPlaylist
{
    readonly ClipStore store, coordStore;
    readonly ReplayController controller, coordController;
    readonly object sync = new();
    Clip? current;
    bool continuous;

    public SayAgainPlaylist(ClipStore store, ReplayController controller, ClipStore coordStore, ReplayController coordController)
    {
        this.store = store;
        this.controller = controller;
        this.coordStore = coordStore;
        this.coordController = coordController;
        controller.Player.Finished += OnFinished;
        coordController.Player.Finished += OnFinished;
    }

    /// <summary>Frequency and coord calls together, newest first.</summary>
    public List<Clip> Items() =>
        store.Snapshot().Concat(coordStore.Snapshot()).OrderByDescending(c => c.EndUtc).ToList();

    /// <summary>The call playing or paused, else the last one played from the page (if still kept).</summary>
    public Clip? Current
    {
        get
        {
            var active = ActivePlayer()?.PlayingClip;
            if (active is not null) return active;
            lock (sync)
            {
                return current is { IsWiped: false } c && Items().Contains(c) ? c : null;
            }
        }
    }

    /// <summary>The call playing (or paused) carries on into the next newer call when it ends.</summary>
    public bool Continuous
    {
        get
        {
            lock (sync) return continuous && ActivePlayer() is not null;
        }
    }

    ReplayPlayer? ActivePlayer() =>
        controller.Player.IsPlaying ? controller.Player
        : coordController.Player.IsPlaying ? coordController.Player
        : null;

    /// <summary>Pauses, carries on, or (when nothing is loaded) plays the selected call, else the newest.</summary>
    public void PlayPause(Clip? selected) => PlayPause(selected, false);

    /// <summary>As <see cref="PlayPause(Clip?)"/>, but the call carries on into the newer calls after it.</summary>
    public void PlayContinuous(Clip? selected) => PlayPause(selected, true);

    void PlayPause(Clip? selected, bool continuously)
    {
        lock (sync)
        {
            var active = ActivePlayer();
            if (active is not null)
            {
                // A different row picked while playing: play that instead
                if (selected is not null && selected != active.PlayingClip)
                {
                    Play(selected, continuously);
                    return;
                }

                // The same call: continuous play turns on (or off) without starting it again
                continuous = continuously;
                if (active.IsPaused) active.Resume();
                else active.Pause();
                return;
            }

            Play(selected ?? Current ?? Items().FirstOrDefault(c => c.IsPlayable), continuously);
        }
    }

    /// <summary>One call older (down the list). From nothing, the newest call.</summary>
    public void Previous(Clip? selected) => Step(selected, +1);

    /// <summary>One call newer (up the list). Stays on the newest.</summary>
    public void Next(Clip? selected) => Step(selected, -1);

    void Step(Clip? selected, int direction)
    {
        lock (sync)
        {
            var items = Items();
            if (items.Count == 0) return;
            var from = Current ?? selected;
            var at = from is null ? -1 : items.IndexOf(from);
            // Silent line calls are listed but have nothing to play: step over them
            if (at < 0)
            {
                at = -1;
                direction = +1;
            }

            var next = at + direction;
            while (next >= 0 && next < items.Count && !items[next].IsPlayable) next += direction;
            if (next < 0 || next >= items.Count)
            {
                // At the end: replay the current one
                if (at >= 0) Play(items[at], continuous);
                return;
            }

            Play(items[next], continuous);
        }
    }

    /// <summary>Plays a call once (the SAY AGAIN key's replays are never continuous).</summary>
    public void Play(Clip? clip)
    {
        lock (sync) Play(clip, false);
    }

    // Call under sync
    void Play(Clip? clip, bool continuously)
    {
        if (clip is not { IsPlayable: true }) return;
        current = clip;
        continuous = continuously;
        (clip.IsCoord ? coordController : controller).Play(clip);
    }

    public void Stop()
    {
        lock (sync) continuous = false;
        controller.Stop();
        coordController.Stop();
    }

    // On the audio thread: decoding the next call is too slow to do there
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

                    Play(items[next], true);
                }
            }
            catch (Exception ex)
            {
                SayAgainLog.Warn("continuous play failed: " + ex.GetType().Name);
            }
        });
    }
}
