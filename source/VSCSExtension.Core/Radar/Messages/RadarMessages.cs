namespace VSCSExtension.Core.Radar.Messages;

/// <summary>The pilot selected on the radar.</summary>
/// <param name="Callsign">The aircraft's callsign.</param>
/// <param name="Name">The pilot's name, if known.</param>
public sealed record SelectedPilot(string Callsign, string? Name);

/// <summary>Another pilot was selected on the radar, or none (<paramref name="Pilot"/> is null).</summary>
public sealed record SelectedPilotChanged(SelectedPilot? Pilot);
