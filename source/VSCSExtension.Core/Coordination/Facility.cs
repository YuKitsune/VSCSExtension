namespace VSCSExtension.Core.Coordination;

/// <summary>
/// The kind of position at the other end of a line. The direct access filters (ENR, TCU, AD, ATIS) go by it.
/// </summary>
public enum Facility
{
    /// <summary>Not known, or none of the others. Shown only under ALL.</summary>
    Unknown,

    /// <summary>En route: centre, flight service and radio positions (CTR, FSS, RDO).</summary>
    Enroute,

    /// <summary>Terminal: approach, departures and flow (APP, DEP, FMP).</summary>
    Terminal,

    /// <summary>Aerodrome: tower, ground, delivery and apron (TWR, GND, DEL, RMP).</summary>
    Aerodrome,

    /// <summary>An ATIS.</summary>
    Atis
}

/// <summary>
/// Works out a position's <see cref="Facility"/> from its callsign.
/// </summary>
public static class Facilities
{
    /// <summary>
    /// The facility a callsign's suffix names: the part after the last underscore, as in BN-SS_CTR or YBBN_ATIS (or
    /// after the last hyphen, if there is no underscore). <see cref="Facility.Unknown"/> for anything else.
    /// </summary>
    public static Facility FromCallsign(string? callsign)
    {
        if (string.IsNullOrWhiteSpace(callsign))
        {
            return Facility.Unknown;
        }

        return Suffix(callsign!) switch
        {
            "CTR" or "CEN" or "FSS" or "RDO" => Facility.Enroute,
            "APP" or "DEP" or "FMP" => Facility.Terminal,
            "TWR" or "GND" or "DEL" or "RMP" => Facility.Aerodrome,
            "ATIS" => Facility.Atis,
            _ => Facility.Unknown
        };
    }

    /// <summary>An observer's callsign, as in ML_OBS: not a station, and not allowed to transmit.</summary>
    public static bool IsObserver(string? callsign)
    {
        return !string.IsNullOrWhiteSpace(callsign) && Suffix(callsign!) == "OBS";
    }

    // The part after the last underscore (or the last hyphen, if there is no underscore), in capitals
    static string Suffix(string callsign)
    {
        var text = callsign.Trim();
        var separator = text.LastIndexOf('_');
        if (separator < 0)
        {
            separator = text.LastIndexOf('-');
        }

        return (separator < 0 ? text : text.Substring(separator + 1)).ToUpperInvariant();
    }
}
