namespace VSCSExtension.Core.Capture;

/// <summary>The kind of stream a <see cref="SourceId"/> names.</summary>
public enum SourceKind
{
    /// <summary>One AFV receiver: what a frequency's transceiver hears. Stored units.</summary>
    Receiver,

    /// <summary>The controller's microphone, as AFV sends it on frequency. Stored units.</summary>
    OwnFrequency,

    /// <summary>The controller's microphone, as vatSys sends it to a line. Real units.</summary>
    OwnLine,

    /// <summary>Another controller on a line, as vatSys receives them. Real units.</summary>
    RemoteLine,
}

/// <summary>One stream of audio being captured.</summary>
/// <param name="Kind">What it is, and so the units its audio is in: see <see cref="SourceKind"/>.</param>
/// <param name="Key">Which one of its kind: the receiver, or the remote user's name.</param>
public readonly record struct SourceId(SourceKind Kind, string Key = "")
{
    public static readonly SourceId OwnFrequency = new(SourceKind.OwnFrequency);
    public static readonly SourceId OwnLine = new(SourceKind.OwnLine);

    public static SourceId Receiver(string key) => new(SourceKind.Receiver, key);

    public static SourceId RemoteLine(string user) => new(SourceKind.RemoteLine, user);
}

/// <summary>
/// Where the taps write what they hear. Writing copies what it is given and never waits, so a tap on an audio thread runs
/// no capture logic. Thread-safe.
/// </summary>
public interface ICaptureWriter
{
    /// <summary>
    /// <paramref name="count"/> samples of mono 48 kHz audio from <paramref name="source"/>, in its kind's units (see
    /// <see cref="SourceKind"/>). Copied: the caller keeps <paramref name="samples"/>.
    /// </summary>
    void Audio(SourceId source, short[] samples, int count);

    /// <summary>
    /// A receiver's stations transmitting changed (AFV's speaker markers), before the audio they are heard in.
    /// </summary>
    /// <param name="source">The receiver.</param>
    /// <param name="frequencyHz">Its frequency.</param>
    /// <param name="callsigns">Who is transmitting now: none when they stop.</param>
    /// <param name="whileTransmitting">The controller is transmitting over them.</param>
    void Speakers(SourceId source, uint frequencyHz, IReadOnlyList<string> callsigns, bool whileTransmitting);

    /// <summary>The controller started or stopped sending on frequency (<see cref="SourceId.OwnFrequency"/>).</summary>
    void Gate(SourceId source, bool open);

    /// <summary>The source has gone: what it was saying is dropped.</summary>
    void Gone(SourceId source);

    /// <summary>What capture needs to know about the controller and their lines has changed.</summary>
    void Context(CaptureContext context);
}

/// <summary>What capture needs to know about the controller and their lines.</summary>
/// <param name="Callsign">The controller's callsign, if they have one.</param>
/// <param name="PositionId">Their position ID, if they have one.</param>
/// <param name="TransmitFrequencies">The frequencies they transmit on.</param>
/// <param name="Lines">The hotlines and coldlines with a call on them.</param>
public sealed record CaptureContext(
    string? Callsign,
    string? PositionId,
    IReadOnlyList<uint> TransmitFrequencies,
    IReadOnlyList<CallLine> Lines)
{
    public static readonly CaptureContext None = new(null, null, [], []);
}

/// <summary>A hotline or coldline with a call on it.</summary>
/// <param name="Name">Who is at the other end, as the line's label names them: the position ID ("SAN"), else the controller's callsign, else the kind of line.</param>
/// <param name="Type">"Hotline" or "Coldline".</param>
/// <param name="IsOpen">Connected: the voice path is open. Otherwise it is ringing in or out.</param>
public sealed record CallLine(string Name, string Type, bool IsOpen);
