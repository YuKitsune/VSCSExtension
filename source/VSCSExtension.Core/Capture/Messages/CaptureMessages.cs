namespace VSCSExtension.Core.Capture.Messages;

/// <summary>
/// A new transmission has started on a frequency the controller listens to. Followed by an
/// <see cref="IncomingTransmissionEnded"/> on the frequency, but a very long transmission is cut in two, and its second
/// part starts again without ending first.
/// </summary>
public sealed record IncomingTransmissionStarted(uint FrequencyHz);

/// <summary>
/// The transmission on a frequency has ended, after the short hangover that keeps a pause from cutting it in two, or it
/// was wiped, or its receiver went.
/// </summary>
public sealed record IncomingTransmissionEnded(uint FrequencyHz);

/// <summary>Someone, the controller included, has started speaking on a line.</summary>
public sealed record LineSpeechStarted(string Callsign);

/// <summary>
/// Line audio has started arriving: vatSys streams an open line all the time, silence included. Followed by
/// <see cref="LineAudioEnded"/>.
/// </summary>
public sealed record LineAudioStarted;

/// <summary>No line audio has arrived for a moment: every line is closed.</summary>
public sealed record LineAudioEnded;

/// <summary>A recording has been captured, and encoded: a transmission, or a line call.</summary>
public sealed record RecordingCaptured(CapturedRecording Recording);

/// <summary>A transmission (received, or the controller's own) or a line call, encoded.</summary>
/// <param name="StartUtc">When it started.</param>
/// <param name="EndUtc">When it ended.</param>
/// <param name="FrequencyHz">A transmission's frequency (the first, for the controller's own); 0 for a line call.</param>
/// <param name="Line">For a line call: "Hotline" or "Coldline", if known.</param>
/// <param name="Participants">Who was on it.</param>
/// <param name="Blocked">More than one station transmitted at once.</param>
/// <param name="BlockedWhileTransmitting">Some of it came in while the controller was transmitting.</param>
/// <param name="IsOwn">The controller's own transmission, or a line call where only they spoke.</param>
/// <param name="IsSilent">A line call where nobody spoke: no audio.</param>
/// <param name="Frames">The audio, as Opus frames. Whoever keeps the recording owns them, and wipes them.</param>
/// <param name="SampleCount">How long the audio is, in samples.</param>
/// <param name="SpeechLevel">How loud its speech is (real RMS).</param>
public sealed record CapturedRecording(
    DateTime StartUtc,
    DateTime EndUtc,
    uint FrequencyHz,
    string? Line,
    IReadOnlyList<Participant> Participants,
    bool Blocked,
    bool BlockedWhileTransmitting,
    bool IsOwn,
    bool IsSilent,
    IReadOnlyList<byte[]> Frames,
    int SampleCount,
    double SpeechLevel);

/// <summary>What a wipe drops.</summary>
public enum WipeKind
{
    /// <summary>Transmissions, received and the controller's own: Audio for VATSIM disconnected.</summary>
    Transmissions,

    /// <summary>Everything, line calls included: the controller disconnected from the network.</summary>
    All,
}

/// <summary>
/// Everything of <paramref name="Kind"/> being captured has been dropped. Every <see cref="RecordingCaptured"/> from before
/// the wipe was published before this, and none from after.
/// </summary>
public sealed record CaptureWiped(WipeKind Kind);

/// <summary>
/// A receiver on the frequency started hearing a station over the controller's transmission: they block each other.
/// Each is followed by a <see cref="BlockingEnded"/> from the same receiver.
/// </summary>
/// <param name="FrequencyHz">The frequency.</param>
/// <param name="Callsign">The station heard.</param>
public sealed record BlockingStarted(uint FrequencyHz, string Callsign);

/// <summary>The receiver no longer hears a station over the controller's transmission on the frequency.</summary>
public sealed record BlockingEnded(uint FrequencyHz);

/// <summary>Nothing can be captured, and so recorded, with this vatSys (or not by this extension).</summary>
/// <param name="Reason">Why, for the UI.</param>
public sealed record CaptureUnavailable(string Reason);
