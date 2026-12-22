namespace VSCSExtension.Core;

/// <summary>How the VSCS writes a frequency. Any module may use it.</summary>
public static class FrequencyFormat
{
    /// <summary>A frequency in MHz, as the VSCS shows it: 118500000 is "118.500".</summary>
    public static string Megahertz(uint hz) =>
        (hz / 1_000_000.0).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
}
