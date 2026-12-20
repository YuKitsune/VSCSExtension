namespace VSCSExtension.Core.Coordination;

/// <summary>
/// The colours of the line keys, as CSS hex colours (#rrggbb). In vatSys, they come from the profile's Colours.xml.
/// </summary>
/// <param name="Hotline">A hotline that is not open (VSCSHotline).</param>
/// <param name="OpenHotline">An open hotline (VSCSOpenHotline).</param>
/// <param name="Coldline">A coldline that is not open (VSCSColdline).</param>
/// <param name="OpenColdline">An open coldline, and the flash of a ringing one (VSCSOpenColdline).</param>
public sealed record LineColours(string Hotline, string OpenHotline, string Coldline, string OpenColdline);

/// <summary>Where the line keys' colours come from.</summary>
public interface ILineColourProvider
{
    /// <summary>The colours, or null if there are none yet (the profile has not loaded), and the UI uses its own.</summary>
    LineColours? GetLineColours();
}
