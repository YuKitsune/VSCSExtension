using vatsys;

namespace VSCSExtension.VatSys;

/// <summary>
/// The short position IDs that the profile's Sectors.xml gives each sector (SAN for SY-N_APP, say), which the VSCS shows
/// in place of callsigns, as on the real console.
/// </summary>
/// <remarks>Use on vatSys's UI thread, which loads the sectors.</remarks>
static class PositionIds
{
    /// <summary>The ID of the position at the other end of a line, or the line's name if it has none.</summary>
    public static string? ForLine(VSCSLine line)
    {
        return IdOf(line.Sector) ?? FindByCallsign(line.Name) ?? NullIfBlank(line.Name);
    }

    /// <summary>
    /// The ID of the position that owns a frequency: the sector with the frequency's name as its callsign, or else the
    /// only sector on the frequency. The frequency's name if neither is found.
    /// </summary>
    public static string ForFrequency(VSCSFrequency frequency)
    {
        return FindByCallsign(frequency.Name)
               ?? FindByFrequency(frequency.Frequency)
               ?? frequency.Name
               ?? string.Empty;
    }

    /// <summary>The ID of the sector with this callsign, or null if there is none.</summary>
    public static string? FindByCallsign(string? callsign)
    {
        if (string.IsNullOrWhiteSpace(callsign))
        {
            return null;
        }

        return IdOf(Sectors().FirstOrDefault(s =>
            string.Equals(s.Callsign, callsign, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Every sector of the profile with a callsign: its callsign, position ID and frequency in Hz (0 if it has none).</summary>
    public static IReadOnlyList<(string Callsign, string? PositionId, uint Frequency)> All()
    {
        return Sectors()
            .Where(s => !string.IsNullOrWhiteSpace(s.Callsign))
            .Select(s => (s.Callsign.Trim().ToUpperInvariant(), IdOf(s), Hz(s.Frequency)))
            .ToList();
    }

    static string? FindByFrequency(uint frequency)
    {
        var matches = Sectors().Where(s => Hz(s.Frequency) == Hz(frequency)).Take(2).ToList();

        // Two sectors can share a frequency. Rather the frequency's own name than the wrong position.
        return matches.Count == 1 ? IdOf(matches[0]) : null;
    }

    static IEnumerable<SectorsVolumes.Sector> Sectors()
    {
        try
        {
            return SectorsVolumes.Loaded
                ? SectorsVolumes.Sectors.Where(s => s is not null && !s.IsDummy).ToList()
                : [];
        }
        catch (Exception)
        {
            // The sectors are changing (a profile loading). The names are shown as they are.
            return [];
        }
    }

    static string? IdOf(SectorsVolumes.Sector? sector)
    {
        return sector is null || sector.IsDummy ? null : NullIfBlank(sector.Name);
    }

    // vatSys keeps frequencies in Hz. Allow for kHz, in case a profile's sectors are read that way.
    static uint Hz(uint frequency) => frequency is > 0 and < 1_000_000 ? frequency * 1000 : frequency;

    static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
