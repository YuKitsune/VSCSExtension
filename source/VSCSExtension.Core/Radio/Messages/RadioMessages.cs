namespace VSCSExtension.Core.Radio.Messages;

/// <summary>The controller has started transmitting. Followed by <see cref="OwnTransmissionEnded"/>.</summary>
public sealed record OwnTransmissionStarted;

/// <summary>The controller has stopped transmitting.</summary>
public sealed record OwnTransmissionEnded;
