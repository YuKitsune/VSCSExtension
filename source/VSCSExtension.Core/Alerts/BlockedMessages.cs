namespace VSCSExtension.Core.Alerts;

/// <summary>
/// A station started transmitting on a frequency while the controller was transmitting on it: they blocked each other.
/// Published once per transmission and frequency, on the audio thread.
/// </summary>
public sealed record BlockedWhileTransmitting(uint FrequencyHz, string Callsign);

/// <summary>
/// A receiver on the frequency started hearing a station over the controller's transmission. Each is followed by a
/// <see cref="BlockingEnded"/> from the same receiver.
/// </summary>
public sealed record BlockingStarted(uint FrequencyHz);

/// <summary>The receiver no longer hears a station over the controller's transmission on the frequency.</summary>
public sealed record BlockingEnded(uint FrequencyHz);
