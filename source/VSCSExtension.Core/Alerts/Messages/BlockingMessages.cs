namespace VSCSExtension.Core.Alerts.Messages;

/// <summary>
/// A receiver on the frequency started hearing a station over the controller's transmission: they block each other.
/// Each is followed by a <see cref="BlockingEnded"/> from the same receiver. Published on the audio thread.
/// </summary>
/// <param name="FrequencyHz">The frequency.</param>
/// <param name="Callsign">The station heard.</param>
public sealed record BlockingStarted(uint FrequencyHz, string Callsign);

/// <summary>The receiver no longer hears a station over the controller's transmission on the frequency.</summary>
public sealed record BlockingEnded(uint FrequencyHz);
