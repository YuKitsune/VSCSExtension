namespace VSCSExtension.Core.Alerts.Messages;

public enum AlertTone { Incoming, Accepted, Refused, Blocked, Quack }

/// <summary>Asks for <paramref name="Tone"/> to be played through vatSys's alert output.</summary>
public sealed record PlayAlertTone(AlertTone Tone);

/// <summary>A tone has started playing. Followed by <see cref="AlertToneEnded"/>, once it and any queued after it end.</summary>
public sealed record AlertToneStarted;

/// <summary>No tone is playing any more.</summary>
public sealed record AlertToneEnded;
