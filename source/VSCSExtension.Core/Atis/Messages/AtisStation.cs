namespace VSCSExtension.Core.Atis.Messages;

/// <summary>
/// A voice ATIS on the air, which the ATIS monitor can listen to.
/// </summary>
/// <param name="Callsign">Its callsign, as YMML_ATIS. Unique among the stations.</param>
/// <param name="Frequency">Its frequency, in Hz, as Audio for VATSIM has it (118100000).</param>
public sealed record AtisStation(string Callsign, uint Frequency)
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
