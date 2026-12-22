namespace VSCSExtension.Core.Alerts.Messages;

/// <summary>One flight plan's handoff state, as vatSys shows it.</summary>
/// <param name="Callsign">Its callsign. Only ever held in memory, never logged.</param>
/// <param name="HandoffIn">Being handed to the controller (vatSys's HandoverIn state).</param>
/// <param name="HandoffOut">Being handed by the controller to someone else (HandoverOut).</param>
/// <param name="TrackedByMe">The controller has jurisdiction.</param>
public sealed record HandoffTrack(string Callsign, bool HandoffIn, bool HandoffOut, bool TrackedByMe);

/// <summary>
/// Every flight plan vatSys has, and its handoff state: published four times a second, so that a handoff waiting can
/// be repeated.
/// </summary>
public sealed record HandoffsSeen(IReadOnlyList<HandoffTrack> Tracks);

/// <summary>Someone refused a handoff from the controller (vatSys said "Handoff refused by ...").</summary>
public sealed record HandoffRefused;
