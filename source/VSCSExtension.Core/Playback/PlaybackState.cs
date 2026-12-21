namespace VSCSExtension.Core.Playback;

/// <summary>Who made a recorded call, as the PLAY BACK list's first column shows it.</summary>
public enum CallDirection
{
    /// <summary>Received on a frequency.</summary>
    Rx,

    /// <summary>The controller's own frequency transmission.</summary>
    Tx,

    /// <summary>A hotline or coldline call, both sides mixed.</summary>
    Coord,
}

/// <summary>One recorded call, as the UI lists it. No audio: the audio never leaves the extension.</summary>
/// <param name="Id">The call's ID, to select it and play it.</param>
/// <param name="Direction">Received, transmitted, or a line call.</param>
/// <param name="Line">For a line call: "Hotline" or "Coldline", if known.</param>
/// <param name="StartUtc">When it started.</param>
/// <param name="EndUtc">When it ended.</param>
/// <param name="DurationSeconds">How long it lasts (0 for a silent line call).</param>
/// <param name="Callsigns">Who called; for a line call, who the line was with.</param>
/// <param name="FrequencyHz">The frequency, in Hz (0 for a line call).</param>
/// <param name="Blocked">Other stations blocked each other: more than one transmitted at once.</param>
/// <param name="BlockedWhileTransmitting">It came in while the controller was transmitting: they blocked each other.</param>
/// <param name="Silent">A line call where nobody spoke: listed, with nothing to play.</param>
public sealed record RecordedCall(
    long Id,
    CallDirection Direction,
    string? Line,
    DateTime StartUtc,
    DateTime EndUtc,
    double DurationSeconds,
    IReadOnlyList<string> Callsigns,
    uint FrequencyHz,
    bool Blocked,
    bool BlockedWhileTransmitting,
    bool Silent);

/// <summary>What a row of the PLAY BACK list is.</summary>
public enum PlaybackRowKind
{
    Call,

    /// <summary>AFK was turned on here: "Away from Keyboard 0402Z".</summary>
    Away,

    /// <summary>AFK was turned off here: "Back at Keyboard 0431Z".</summary>
    Back,
}

/// <summary>One row of the PLAY BACK list, newest first: a call, or an AFK marker between calls.</summary>
/// <param name="Kind">A call or a marker.</param>
/// <param name="Call">The call, for a call row.</param>
/// <param name="AtUtc">When AFK was turned on or off, for a marker row.</param>
public sealed record PlaybackRow(PlaybackRowKind Kind, RecordedCall? Call, DateTime? AtUtc);

/// <summary>The call being replayed.</summary>
/// <param name="CallId">The call's ID.</param>
/// <param name="Who">Who called, as the SAY AGAIN key shows it ("QFA123", "You", or the line call's controllers).</param>
/// <param name="Where">The frequency ("118.500"), or "Hotline" / "Coldline" for a line call.</param>
/// <param name="Paused">Held where it stopped.</param>
/// <param name="Continuous">It carries on into the next newer call when it ends.</param>
/// <param name="PositionSeconds">How far into it, in seconds of what is heard.</param>
/// <param name="LengthSeconds">How long it plays for at the replay speed.</param>
public sealed record NowPlaying(
    long CallId,
    string Who,
    string Where,
    bool Paused,
    bool Continuous,
    double PositionSeconds,
    double LengthSeconds);

/// <summary>Recording and replay, as the SAY AGAIN key and PLAY BACK show them (the list apart).</summary>
/// <param name="Available">Calls are recorded with this vatSys. If not, <paramref name="DisabledReason"/> says why.</param>
/// <param name="DisabledReason">Why recording is off, if it is.</param>
/// <param name="Playing">The call being replayed, or null.</param>
public sealed record PlaybackState(bool Available, string? DisabledReason, NowPlaying? Playing);

/// <summary>Recording and replay's part of the state the UI loads when it connects.</summary>
public sealed record PlaybackSnapshot(PlaybackState State, IReadOnlyList<PlaybackRow> Calls, PlaybackSettings Settings);
