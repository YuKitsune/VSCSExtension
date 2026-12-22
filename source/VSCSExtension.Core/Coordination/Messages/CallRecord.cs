namespace VSCSExtension.Core.Coordination.Messages;

/// <summary>Which way a call went.</summary>
public enum CallDirection
{
    /// <summary>The other end called this controller.</summary>
    Incoming,

    /// <summary>This controller called the other end.</summary>
    Outgoing
}

/// <summary>
/// A call in the history, as the telephone page's call list shows it.
/// </summary>
/// <param name="Id">The entry's ID, unique while the extension runs.</param>
/// <param name="Line">The line the call was on.</param>
/// <param name="Name">The position at the other end, as its key shows it.</param>
/// <param name="Callsign">The callsign at the other end, if one was known.</param>
/// <param name="Direction">Which way the call went.</param>
/// <param name="Time">When the call started.</param>
/// <param name="Answered">The voice path opened.</param>
/// <param name="Ended">The call is over.</param>
public sealed record CallRecord(
    long Id,
    LineKey Line,
    string Name,
    string? Callsign,
    CallDirection Direction,
    DateTimeOffset Time,
    bool Answered,
    bool Ended);
