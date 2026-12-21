namespace VSCSExtension.Core.Atis;

/// <summary>
/// A voice ATIS on the air, which the ATIS monitor can listen to.
/// </summary>
/// <param name="Callsign">Its callsign, as YMML_ATIS. Unique among the stations.</param>
/// <param name="Frequency">Its frequency, in Hz, as Audio for VATSIM has it (118100000).</param>
/// <param name="Latitude">Where it transmits from, in degrees: its aerodrome.</param>
/// <param name="Longitude">Where it transmits from, in degrees.</param>
/// <param name="Own">The controller's own ATIS, broadcast from this vatSys.</param>
/// <param name="Letter">Its letter, if known. Only the controller's own ATIS's is: another's would need its text from
/// the network, which the extension does not ask for.</param>
public sealed record AtisStation(
    string Callsign,
    uint Frequency,
    double Latitude,
    double Longitude,
    bool Own,
    char? Letter = null)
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
/// The ATISes the controller can hear, and the one being heard.
/// </summary>
/// <param name="Stations">The voice ATISes on the air: the controller's own first, then the others within visibility
/// range.</param>
/// <param name="Heard">The frequency the ATIS monitor is listening to, in Hz, or null if it is not listening.</param>
public sealed record AtisState(IReadOnlyList<AtisStation> Stations, uint? Heard)
{
    /// <summary>No ATIS, and nothing heard.</summary>
    public static AtisState None { get; } = new([], null);
}
