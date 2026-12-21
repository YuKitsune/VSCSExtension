using System.Text.Json.Serialization;

namespace VSCSExtension.Core.Playback;

/// <summary>Someone in a recording: a <see cref="FrequencyParticipant"/> or a <see cref="CallParticipant"/>.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(FrequencyParticipant), "frequency")]
[JsonDerivedType(typeof(CallParticipant), "call")]
public abstract record Participant;

/// <summary>A station heard, or the controller, on a frequency.</summary>
/// <param name="Callsign">Their callsign, or null when nobody's was caught.</param>
/// <param name="PositionId">For a controller with one, their position ID (e.g. "SAN").</param>
/// <param name="FrequencyHz">The frequency, in Hz.</param>
public sealed record FrequencyParticipant(string? Callsign, string? PositionId, uint FrequencyHz) : Participant;

/// <summary>A controller on a line call.</summary>
/// <param name="PositionId">Their position ID (e.g. "SAN"), or their callsign if they have none.</param>
public sealed record CallParticipant(string PositionId) : Participant;

/// <summary>What a recording is, as the PLAY BACK list's first column shows it.</summary>
public enum RecordingDirection
{
    /// <summary>A transmission received on a frequency.</summary>
    Rx,

    /// <summary>The controller's own frequency transmission.</summary>
    Tx,

    /// <summary>A line call (hotline or coldline), both sides mixed.</summary>
    Coord,
}

/// <summary>
/// One recording, as the UI lists it: a transmission (received, or the controller's own) or a line call. No audio: the
/// audio never leaves the extension.
/// </summary>
/// <param name="Id">The recording's ID, to select it and play it.</param>
/// <param name="Direction">A transmission received or made, or a line call.</param>
/// <param name="Line">For a line call: "Hotline" or "Coldline", if known.</param>
/// <param name="StartUtc">When it started.</param>
/// <param name="EndUtc">When it ended.</param>
/// <param name="DurationSeconds">How long it lasts (0 for a silent line call).</param>
/// <param name="Participants">
/// Who was on it. For a transmission, who transmitted and on which frequency; the controller's own transmission has one for each
/// frequency it went out on. On a line call, who the line was with.
/// </param>
/// <param name="Blocked">Other stations blocked each other: more than one transmitted at once.</param>
/// <param name="BlockedWhileTransmitting">It was received while the controller was transmitting: they blocked each other.</param>
/// <param name="Silent">A line call where nobody spoke: listed, with nothing to play.</param>
public sealed record Recording(
    long Id,
    RecordingDirection Direction,
    string? Line,
    DateTime StartUtc,
    DateTime EndUtc,
    double DurationSeconds,
    IReadOnlyList<Participant> Participants,
    bool Blocked,
    bool BlockedWhileTransmitting,
    bool Silent);

/// <summary>The recording being replayed.</summary>
/// <param name="Recording">The recording, as the PLAY BACK list has it.</param>
/// <param name="Paused">Held where it stopped.</param>
/// <param name="Continuous">It carries on into the next newer recording when it ends.</param>
/// <param name="PositionSeconds">How far into it, in seconds of what is heard.</param>
/// <param name="LengthSeconds">How long it plays for at the replay speed.</param>
public sealed record NowPlaying(
    Recording Recording,
    bool Paused,
    bool Continuous,
    double PositionSeconds,
    double LengthSeconds);

/// <summary>Recording and replay, as the SAY AGAIN key and PLAY BACK show them (the list apart).</summary>
/// <param name="Available">Recording works with this vatSys. If not, <paramref name="DisabledReason"/> says why.</param>
/// <param name="DisabledReason">Why recording is off, if it is.</param>
/// <param name="Playing">The recording being replayed, or null.</param>
public sealed record PlaybackState(bool Available, string? DisabledReason, NowPlaying? Playing);

/// <summary>Recording and replay's part of the state the UI loads when it connects.</summary>
public sealed record PlaybackSnapshot(PlaybackState State, IReadOnlyList<Recording> Recordings, PlaybackSettings Settings);
