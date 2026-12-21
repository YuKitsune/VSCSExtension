namespace VSCSExtension.Core.Alerts;

/// <summary>When the Blocked tone plays.</summary>
public enum BlockedTone
{
    /// <summary>No tone: Blocked is only shown.</summary>
    Off,

    /// <summary>As soon as a station calls over the controller, while they still transmit.</summary>
    During,

    /// <summary>When the controller lets go of push to talk.</summary>
    After,
}

/// <summary>
/// The handoff and Blocked (overtransmission) alerts. The extension keeps them in the <c>Alerts</c> section of
/// VSCSExtension.json. The tones play at vatSys's own alert volume.
/// </summary>
public sealed class AlertSettings
{
    /// <summary>Handoff Alert: tones for a handoff to you, your handoff accepted, and your handoff refused. Off by default.</summary>
    public bool HandoffAlert { get; set; }

    /// <summary>Seconds between repeats while a handoff to you waits: 3-10, or <see cref="RepeatOff"/>.</summary>
    public int HandoffRepeatSeconds { get; set; } = 5;

    /// <summary><see cref="HandoffRepeatSeconds"/> value for "don't repeat".</summary>
    public const int RepeatOff = 2;

    /// <summary>The repeat interval, or null for no repeat.</summary>
    public TimeSpan? HandoffRepeat() =>
        HandoffRepeatSeconds <= RepeatOff ? null : TimeSpan.FromSeconds(HandoffRepeatSeconds);

    /// <summary>
    /// Display the overtransmission alert: BLOCKED on the SAY AGAIN key, and the blocked frequency flashing red. On by
    /// default.
    /// </summary>
    public bool ShowBlocked { get; set; } = true;

    /// <summary>A tone when the controller is blocked, and when. Off by default.</summary>
    public BlockedTone BlockedTone { get; set; } = BlockedTone.Off;

    /// <summary>Brings every value into its range.</summary>
    public void Normalise()
    {
        HandoffRepeatSeconds = Math.Max(RepeatOff, Math.Min(10, HandoffRepeatSeconds));
        if (!Enum.IsDefined(typeof(BlockedTone), BlockedTone)) BlockedTone = BlockedTone.Off;
    }

    /// <summary>A copy, so a change can be checked before it is applied.</summary>
    public AlertSettings Clone() => (AlertSettings)MemberwiseClone();
}
