using VSCSExtension.Core.Radar.Messages;

namespace VSCSExtension.Core.Radar;

/// <summary>
/// The pilot the controller has selected on the radar. PLAY BACK highlights their calls. A provider
/// publishes <see cref="SelectedPilotChanged"/>.
/// </summary>
public interface ISelectedPilotProvider
{
    /// <summary>The selected pilot, or null if no track with a pilot is selected.</summary>
    SelectedPilot? GetSelectedPilot();
}
