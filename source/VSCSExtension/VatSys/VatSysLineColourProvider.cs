using System.Drawing;
using vatsys;
using VSCSExtension.Core.Coordination;

namespace VSCSExtension.VatSys;

/// <summary>
/// The line keys' colours from the profile's Colours.xml, as vatSys loaded them, so the VSCS matches vatSys's own.
/// </summary>
sealed class VatSysLineColourProvider : ILineColourProvider
{
    public LineColours? GetLineColours()
    {
        // vatSys loads the colours with the profile
        if (!Colours.Loaded)
        {
            return null;
        }

        try
        {
            return new LineColours(
                Hex(Colours.GetColour(Colours.Identities.VSCSHotline)),
                Hex(Colours.GetColour(Colours.Identities.VSCSOpenHotline)),
                Hex(Colours.GetColour(Colours.Identities.VSCSColdline)),
                Hex(Colours.GetColour(Colours.Identities.VSCSOpenColdline)));
        }
        catch (Exception)
        {
            // A profile without these colours. The UI uses its own.
            return null;
        }
    }

    static string Hex(Color colour) => $"#{colour.R:x2}{colour.G:x2}{colour.B:x2}";
}
