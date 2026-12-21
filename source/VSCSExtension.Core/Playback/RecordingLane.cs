using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Playback.Audio;

namespace VSCSExtension.Core.Playback;

/// <summary>
/// One kind of recording, transmissions or line calls: where its recordings are finalized and stored, and the player
/// that replays them. <see cref="PlaybackService"/> has one of each.
/// </summary>
public sealed class RecordingLane : IDisposable
{
    /// <param name="cap">The longest recordings are kept, whatever the settings say.</param>
    /// <param name="time">The time, which recordings expire by.</param>
    /// <param name="logger">Where diagnostics go.</param>
    public RecordingLane(TimeSpan cap, TimeProvider time, ILogger logger)
    {
        Store = new ClipStore(cap, time);
        Finalizer = new ClipFinalizer(Store, logger);
        Player = new ReplayPlayer();
    }

    /// <summary>The recordings kept, newest first.</summary>
    public ClipStore Store { get; }

    /// <summary>Where the recorders send what they record, to be encoded and stored.</summary>
    public ClipFinalizer Finalizer { get; }

    /// <summary>Replays these recordings, into vatSys's mixer for them.</summary>
    public ReplayPlayer Player { get; }

    /// <summary>A replay is playing (not paused).</summary>
    public bool Replaying => Player.PlayingClip is not null && !Player.IsPaused;

    /// <summary>Stops any replay, and wipes every recording, kept or still being stored.</summary>
    public void Wipe()
    {
        Player.Stop();
        Finalizer.DiscardPending();
        Store.Clear();
    }

    /// <summary>Stores nothing more.</summary>
    public void Dispose() => Finalizer.Dispose();
}
