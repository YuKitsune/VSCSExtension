using VSCSExtension.Core.Radio;

namespace VSCSExtension.Core.Radio.Messages;

/// <summary>The controller has started transmitting. Followed by <see cref="OwnTransmissionEnded"/>.</summary>
public sealed record OwnTransmissionStarted;

/// <summary>The controller has stopped transmitting.</summary>
public sealed record OwnTransmissionEnded;

/// <summary>The frequencies on the VSCS, after any was added or removed, or changed.</summary>
public sealed record RadioStationsChanged(IReadOnlyList<RadioStation> Stations);

/// <summary>
/// What the Radio Messages window shows changed: its title, whether the controller may send, or who to.
/// </summary>
public sealed record RadioMessagesChanged(RadioMessagesState State);
