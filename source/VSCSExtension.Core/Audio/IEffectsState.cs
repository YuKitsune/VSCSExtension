namespace VSCSExtension.Core.Audio;

/// <summary>What Pause Media and Duck Discord follow: their settings, and whether the radio is busy. Thread-safe.</summary>
public interface IEffectsState
{
    EffectsSettings Settings { get; }

    /// <summary>
    /// Receiving, transmitting, a line open, a replay playing (not paused), or a tone playing: other apps' media waits.
    /// </summary>
    bool RadioBusy { get; }
}
