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
    MonitorOut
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
/// <param name="Label">The line's name, as the profile gives it: one entry for each line of text.</param>
/// <param name="Callsign">The callsign at the other end, if one is known (for example, if the controller is online).</param>
/// <param name="Type">How the line behaves when it is called.</param>
/// <param name="State">The state of the line.</param>
/// <param name="Available">False when the line cannot be called now, for example because nobody is at the other end.</param>
/// <param name="Facility">The kind of position at the other end.</param>
/// <param name="Busy">The line is idle, and the other end rejected the call this controller last made on it, a moment
/// ago (for a few seconds).</param>
/// <param name="QueuePosition">Ringing in: the call's place in the call queue, in the order the calls rang in, from 0
/// for the first in line. Null when the line is not ringing in.</param>
/// <param name="IsSectorLine">The line is to a sector whose own position is offline, and calls the controller who has
/// the sector (<see cref="Callsign"/>), not a controller's own position. Calls only go out on it: one that comes in from
/// that controller rings on their own line.</param>
public sealed record CoordinationLine(
    LineKey Key,
    IReadOnlyList<string> Label,
    string? Callsign,
    LineType Type,
    LineState State,
    bool Available,
    Facility Facility = Facility.Unknown,
    bool Busy = false,
    int? QueuePosition = null,
    bool IsSectorLine = false);

/// <summary>
/// The kind of position at the other end of a line.
/// </summary>
public enum Facility
{
    /// <summary>Not known, or none of the others.</summary>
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
