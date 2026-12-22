namespace VSCSExtension.Core.Radio;

/// <summary>
/// A frequency any VSCS can add, beside the controller's own stations: Guard (121.500, the emergency frequency) and
/// Unicom (122.800). Heard and transmitted on from the same transceiver sites as the controller's own frequencies.
/// </summary>
public enum SpecialFrequency
{
    Guard,
    Unicom
}

public static class SpecialFrequencies
{
    /// <summary>Both, in the order they are offered.</summary>
    public static readonly IReadOnlyList<SpecialFrequency> All = [SpecialFrequency.Guard, SpecialFrequency.Unicom];

    /// <summary>The frequency in Hz.</summary>
    public static uint Hz(SpecialFrequency special) => special switch
    {
        SpecialFrequency.Guard => 121_500_000,
        SpecialFrequency.Unicom => 122_800_000,
        _ => throw new ArgumentOutOfRangeException(nameof(special), special, null)
    };

    /// <summary>The name to show, to add it by (<see cref="StationOption.Callsign"/>), and of the station in vatSys: "GUARD".</summary>
    public static string Name(SpecialFrequency special) => special switch
    {
        SpecialFrequency.Guard => "GUARD",
        SpecialFrequency.Unicom => "UNICOM",
        _ => throw new ArgumentOutOfRangeException(nameof(special), special, null)
    };

    /// <summary>The station's ID in <see cref="RadioStation.Id"/>: "guard". It is always the same.</summary>
    public static string Id(SpecialFrequency special) => Name(special).ToLowerInvariant();

    /// <summary>Whether the ID is Guard's or Unicom's, and which.</summary>
    public static bool TryParseId(string id, out SpecialFrequency special) => TryFind(id, Id, out special);

    /// <summary>Whether the name (as added, any case) is Guard's or Unicom's, and which.</summary>
    public static bool TryParseName(string name, out SpecialFrequency special) =>
        TryFind(name.Trim().ToUpperInvariant(), Name, out special);

    static bool TryFind(string value, Func<SpecialFrequency, string> of, out SpecialFrequency special)
    {
        foreach (var candidate in All)
        {
            if (string.Equals(of(candidate), value, StringComparison.Ordinal))
            {
                special = candidate;
                return true;
            }
        }

        special = default;
        return false;
    }
}
