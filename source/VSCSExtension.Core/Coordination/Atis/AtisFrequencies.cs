namespace VSCSExtension.Core.Coordination.Atis;

/// <summary>
/// Converts the frequencies that stations report on the VATSIM network into Audio for VATSIM's.
/// </summary>
public static class AtisFrequencies
{
    /// <summary>
    /// A network (FSD) frequency, in Hz as Audio for VATSIM has it, or null if it is not a VHF frequency. The network
    /// gives the kHz above 100 MHz (18100 for 118.100 MHz). An 8.33 kHz channel's name ending in .x20 or .x70 (118.020)
    /// is the 25 kHz frequency 5 kHz above it (118.025 MHz), as the ATIS plugin uploads its ATISes.
    /// </summary>
    public static uint? FromNetwork(int frequency)
    {
        // 108.000 to 136.975 MHz: some ATISes are on a VOR's frequency
        if (frequency < 8000 || frequency >= 37000)
        {
            return null;
        }

        var hz = (uint)(frequency + 100000) * 1000;
        return hz % 50000 == 20000 ? hz + 5000 : hz;
    }
}
