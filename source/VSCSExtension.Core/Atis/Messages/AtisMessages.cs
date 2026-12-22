namespace VSCSExtension.Core.Atis.Messages;

/// <summary>
/// A voice ATIS the controller can listen to through the ATIS monitor.
/// </summary>
/// <param name="Callsign">Its callsign, as YMML_ATIS. Unique among the monitors.</param>
/// <param name="Aerodrome">Its aerodrome, as YMML.</param>
/// <param name="IsReceiving">The ATIS monitor receives it, so the controller hears it. One ATIS at most.</param>
public sealed record AtisMonitor(string Callsign, string Aerodrome, bool IsReceiving);

/// <summary>
/// An ATIS came on or went off the air, or the one received changed. Every ATIS the controller can listen to: their own
/// first, then the others within visibility range.
/// </summary>
public sealed record AtisMonitorsChanged(IReadOnlyList<AtisMonitor> Monitors);

/// <summary>
/// The ATISes on the air, or what the ATIS monitor receives, changed. Published by the <see cref="IAtisProvider"/> as its
/// system tells it, and once when it starts.
/// </summary>
/// <param name="Stations">The voice ATISes on the air: the controller's own first, then the others within visibility
/// range.</param>
/// <param name="ReceiveFrequency">The frequency the ATIS monitor receives, in Hz, or null when its receive is off.</param>
public sealed record AtisStateChanged(IReadOnlyList<AtisStation> Stations, uint? ReceiveFrequency);
