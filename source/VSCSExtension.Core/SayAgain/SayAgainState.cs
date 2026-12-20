namespace VSCSExtension.Core.SayAgain;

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
/// <param name="Blocked">More than one station transmitted at once.</param>
/// <param name="OverYou">It came in while the controller was transmitting (Blocked).</param>
/// <param name="Silent">A line call where nobody spoke: listed, with nothing to play.</param>
public sealed record SayAgainCall(
    long Id,
    CallDirection Direction,
    string? Line,
    DateTime StartUtc,
    DateTime EndUtc,
    double DurationSeconds,
    IReadOnlyList<string> Callsigns,
    uint FrequencyHz,
    bool Blocked,
    bool OverYou,
    bool Silent);

/// <summary>What a row of the PLAY BACK list is.</summary>
public enum SayAgainRowKind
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
public sealed record SayAgainRow(SayAgainRowKind Kind, SayAgainCall? Call, DateTime? AtUtc);

/// <summary>The call being replayed.</summary>
/// <param name="CallId">The call's ID.</param>
/// <param name="Who">Who called, as the SAY AGAIN key shows it ("QFA123", "You", or the line call's controllers).</param>
/// <param name="Where">The frequency ("118.500"), or "Hotline" / "Coldline" for a line call.</param>
/// <param name="Paused">Held where it stopped.</param>
/// <param name="Continuous">It carries on into the next newer call when it ends.</param>
/// <param name="PositionSeconds">How far into it, in seconds of what is heard.</param>
/// <param name="LengthSeconds">How long it plays for at the replay speed.</param>
public sealed record SayAgainPlayback(
    long CallId,
    string Who,
    string Where,
    bool Paused,
    bool Continuous,
    double PositionSeconds,
    double LengthSeconds);

/// <summary>A station that called over the controller's transmission: who, and on which frequency.</summary>
public sealed record SayAgainBlocked(string Callsign, string Where);

/// <summary>The newest frequency call from someone else (the Last Tx call-out).</summary>
public sealed record SayAgainLastCall(string Who, string Where, DateTime EndUtc);

/// <summary>Everything about Say Again the UI shows, except the list (<see cref="SayAgainRow"/>s).</summary>
/// <param name="Available">Say Again works with this vatSys. If not, <paramref name="DisabledReason"/> says why.</param>
/// <param name="DisabledReason">Why it is off, if it is.</param>
/// <param name="Playback">The call being replayed, or null.</param>
/// <param name="Blocked">Who called over the controller, while the SAY AGAIN key should show BLOCKED; otherwise null.</param>
/// <param name="BlockedFrequencies">The frequencies being called on over the controller right now (they flash red).</param>
/// <param name="LastTx">The newest call from someone else on a frequency, or null.</param>
/// <param name="SelectedPilot">The pilot selected on the radar, or null.</param>
/// <param name="HighlightSelectedPilot">Highlight the selected pilot's calls (the setting).</param>
/// <param name="Afk">AFK is on.</param>
/// <param name="Status">What Say Again is hooked into, for the settings page.</param>
public sealed record SayAgainState(
    bool Available,
    string? DisabledReason,
    SayAgainPlayback? Playback,
    SayAgainBlocked? Blocked,
    IReadOnlyList<uint> BlockedFrequencies,
    SayAgainLastCall? LastTx,
    SelectedPilot? SelectedPilot,
    bool HighlightSelectedPilot,
    bool Afk,
    IReadOnlyList<string> Status);

/// <summary>Say Again's part of the state the UI loads when it connects.</summary>
public sealed record SayAgainSnapshot(SayAgainState State, IReadOnlyList<SayAgainRow> Calls, SayAgainSettings Settings);
