namespace VSCSExtension.Core.Radar;

/// <summary>The pilot selected on the radar.</summary>
/// <param name="Callsign">The aircraft's callsign.</param>
/// <param name="Name">The pilot's name, if known.</param>
public sealed record SelectedPilot(string Callsign, string? Name);

/// <summary>
/// The pilot the controller has selected on the radar. PLAY BACK highlights their calls.
/// </summary>
public interface ISelectedPilotProvider
{
    /// <summary>The selected pilot, or null if no track with a pilot is selected.</summary>
    SelectedPilot? GetSelectedPilot();

    /// <summary>Raised when another pilot is selected, or none. Can be raised on any thread.</summary>
    event EventHandler? SelectedPilotChanged;
}
