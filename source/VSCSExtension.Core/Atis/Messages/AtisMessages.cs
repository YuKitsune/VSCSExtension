namespace VSCSExtension.Core.Atis.Messages;

/// <summary>
/// A voice ATIS the controller can listen to, with an ATIS monitor button.
/// </summary>
/// <param name="Callsign">Its callsign, as YMML_ATIS. Unique among the monitors.</param>
/// <param name="Aerodrome">Its aerodrome, as YMML: the button's label.</param>
/// <param name="Heard">The ATIS monitor is listening to it.</param>
public sealed record AtisMonitor(string Callsign, string Aerodrome, bool Heard);

/// <summary>
/// An ATIS came on or went off the air, or the one heard changed. Every ATIS the controller can listen to: their own
/// first, then the others within visibility range.
/// </summary>
public sealed record AtisMonitorsChanged(IReadOnlyList<AtisMonitor> Monitors);
