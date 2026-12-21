namespace VSCSExtension.Core.Alerts;

/// <summary>
/// A station started transmitting on a frequency while the controller was transmitting on it: they blocked each other.
/// Published once per transmission and frequency, on the audio thread.
/// </summary>
public sealed record BlockedWhileTransmitting(uint FrequencyHz, string Callsign);
