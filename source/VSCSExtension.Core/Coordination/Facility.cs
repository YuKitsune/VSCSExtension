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

        var text = callsign!.Trim();
        var separator = text.LastIndexOf('_');
        if (separator < 0)
        {
            separator = text.LastIndexOf('-');
        }

        var suffix = separator < 0 ? text : text.Substring(separator + 1);
        return suffix.ToUpperInvariant() switch
        {
            "CTR" or "CEN" or "FSS" or "RDO" => Facility.Enroute,
            "APP" or "DEP" or "FMP" => Facility.Terminal,
            "TWR" or "GND" or "DEL" or "RMP" => Facility.Aerodrome,
            "ATIS" => Facility.Atis,
            _ => Facility.Unknown
        };
    }
}
