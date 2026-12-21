namespace VSCSExtension.Core.Playback.Audio;

/// <summary>The receivers that transmissions are recorded from.</summary>
public interface IFrequencyReceivers
{
    /// <summary>
    /// True while a transmission is being recorded on any frequency the controller listens to, and for the short hangover after
    /// it. Taken from the audio itself, so it follows each transmission closely. Can be read on any thread, quickly.
    /// </summary>
    bool Receiving { get; }
}
