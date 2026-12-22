namespace VSCSExtension.Core.Atis;

/// <summary>
/// A voice ATIS on the air, which the ATIS monitor can listen to.
/// </summary>
/// <param name="Callsign">Its callsign, as YMML_ATIS. Unique among the stations.</param>
/// <param name="Frequency">Its frequency, in Hz, as Audio for VATSIM has it (118100000).</param>
/// <param name="Latitude">Where it transmits from, in degrees: its aerodrome.</param>
/// <param name="Longitude">Where it transmits from, in degrees.</param>
public sealed record AtisStation(
    string Callsign,
    uint Frequency,
    double Latitude,
    double Longitude)
{
    /// <summary>The aerodrome: the callsign before its underscore (YMML).</summary>
    public string Aerodrome
    {
        get
        {
            var separator = Callsign.IndexOf('_');
            return (separator > 0 ? Callsign.Substring(0, separator) : Callsign).ToUpperInvariant();
        }
    }
}

/// <summary>
/// The ATISes the controller can hear, and the frequency the ATIS monitor receives.
/// </summary>
/// <param name="Stations">The voice ATISes on the air: the controller's own first, then the others within visibility
/// range.</param>
/// <param name="ReceiveFrequency">The frequency the ATIS monitor receives, in Hz, or null when its receive is off.</param>
public sealed record AtisState(IReadOnlyList<AtisStation> Stations, uint? ReceiveFrequency)
{
    /// <summary>No ATIS, and nothing received.</summary>
    public static AtisState None { get; } = new([], null);
}
