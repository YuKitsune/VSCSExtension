namespace VSCSExtension.Core.Coordination.Messages;

/// <summary>
/// How a line behaves when it is called.
/// </summary>
public enum LineType
{
    /// <summary>
    /// The voice path opens as soon as the caller activates the line. The reciever need not answer.
    /// </summary>
    Hotline,

    /// <summary>
    /// The line rings until the called controller answers it.
    /// </summary>
    Coldline,

    /// <summary>
    /// This controller can listen to the other end.
    /// </summary>
    MonitorIn,

    /// <summary>
    /// The other end can listen to this controller.
    /// </summary>
    MonitorOut,

    /// <summary>
    /// This controller can listen to an ATIS: connected while it is heard. Not a call: it is on no direct access tab, is
    /// not in the call history, and the END key leaves it alone.
    /// </summary>
    AtisMonitor
}

/// <summary>
/// The state of a line, from this controller's point of view.
/// </summary>
public enum LineState
{
    /// <summary>
    /// No call on the line.
    /// </summary>
    Idle,

    /// <summary>
    /// The other end is calling this controller, and the call has not been answered.
    /// </summary>
    Incoming,

    /// <summary>
    /// This controller is calling the other end, and the call has not been answered.
    /// </summary>
    Outgoing,

    /// <summary>
    /// The voice path is open.
    /// </summary>
    Connected
}

/// <summary>
/// The address of a line: the provider that owns it, and the provider's own ID for it.
/// </summary>
public readonly record struct LineKey(string Provider, string Id)
{
    public override string ToString() => $"{Provider}/{Id}";
}

/// <summary>
/// A coordination line, as one <see cref="ICoordinationProvider"/> reports it.
/// </summary>
/// <param name="Key">The address of the line. Unique among all the providers' lines.</param>
/// <param name="Label">The text on the line's key, one entry for each row.</param>
/// <param name="Callsign">The callsign at the other end, if one is known (for example, if the controller is online).</param>
/// <param name="Type">How the line behaves when it is called.</param>
/// <param name="State">The state of the line.</param>
/// <param name="Available">False when the line cannot be called now, for example because nobody is at the other end.</param>
/// <param name="Facility">The kind of position at the other end, which the direct access filters go by.</param>
/// <param name="Own">The other end is this controller's own, as their own ATIS is.</param>
public sealed record CoordinationLine(
    LineKey Key,
    IReadOnlyList<string> Label,
    string? Callsign,
    LineType Type,
    LineState State,
    bool Available,
    Facility Facility = Facility.Unknown,
    bool Own = false);

/// <summary>
/// The kind of position at the other end of a line. The direct access filters (ENR, TCU, AD, ATIS) go by it.
/// </summary>
public enum Facility
{
    /// <summary>Not known, or none of the others. Shown only under ALL.</summary>
    Unknown,

    /// <summary>En route: centre, flight service and radio positions (CTR, FSS, RDO).</summary>
    Enroute,

    /// <summary>Terminal: approach, departures and flow (APP, DEP, FMP).</summary>
    Terminal,

    /// <summary>Aerodrome: tower, ground, delivery and apron (TWR, GND, DEL, RMP).</summary>
    Aerodrome,

    /// <summary>An ATIS.</summary>
    Atis
}
