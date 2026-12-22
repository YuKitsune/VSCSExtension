using VSCSExtension.Core.Radio.Messages;

namespace VSCSExtension.Core.Radio;

/// <summary>Guard's and Unicom's frequencies, names and IDs.</summary>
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

    /// <summary>
    /// The name to show, to add it by (<see cref="StationOption.Callsign"/>), and of the station in vatSys: "GUARD".
    /// </summary>
    public static string Name(SpecialFrequency special) => special switch
    {
        SpecialFrequency.Guard => "GUARD",
        SpecialFrequency.Unicom => "UNICOM",
        _ => throw new ArgumentOutOfRangeException(nameof(special), special, null)
    };

    /// <summary>The station's ID in <see cref="RadioStation.Id"/>: "guard". It is always the same.</summary>
    public static string Id(SpecialFrequency special) => Name(special).ToLowerInvariant();

    /// <summary>Whether the name (as added, any case) is Guard's or Unicom's, and which.</summary>
    public static bool TryParseName(string name, out SpecialFrequency special) =>
        TryFind(name.Trim().ToUpperInvariant(), out special);

    /// <summary>Whether a station with this name and frequency is Guard or Unicom, and which.</summary>
    public static bool TryFind(string? name, uint hz, out SpecialFrequency special) =>
        TryFind(name, out special) && Hz(special) == hz;

    static bool TryFind(string? name, out SpecialFrequency special)
    {
        foreach (var candidate in All)
        {
            if (string.Equals(Name(candidate), name, StringComparison.Ordinal))
            {
                special = candidate;
                return true;
            }
        }

        special = default;
        return false;
    }
}
