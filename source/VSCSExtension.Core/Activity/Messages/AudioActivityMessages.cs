namespace VSCSExtension.Core.Activity.Messages;

/// <summary>What the controller can hear, or is saying, right now.</summary>
[Flags]
public enum AudioActivity
{
    None = 0,

    /// <summary>A transmission is being received on a frequency the controller listens to.</summary>
    Receiving = 1,

    /// <summary>The controller is transmitting.</summary>
    Transmitting = 2,

    /// <summary>A hotline or coldline is connected.</summary>
    LineCall = 4,

    /// <summary>Line audio is arriving.</summary>
    LineAudio = 8,

    /// <summary>A recording is playing.</summary>
    Replay = 16,

    /// <summary>An alert tone is playing.</summary>
    Tone = 32,
}

/// <summary>The audio activity has changed: <paramref name="Activity"/> is all of it now.</summary>
public sealed record AudioActivityChanged(AudioActivity Activity);
