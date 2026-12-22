namespace VSCSExtension.Core.Session.Messages;

/// <summary>The controller has disconnected from the network. For privacy, nothing recorded survives it.</summary>
public sealed record NetworkDisconnected;

/// <summary>Audio for VATSIM has disconnected. For privacy, no transmission recorded survives it.</summary>
public sealed record AfvDisconnected;

/// <summary>
/// Who the controller is on the network.
/// </summary>
/// <param name="Connected">The controller is connected to the network.</param>
/// <param name="Callsign">The controller's callsign, if connected.</param>
/// <param name="CanTransmit">
/// Connected as a controller, who may transmit on the frequencies. False for observers, who may only listen.
/// </param>
/// <param name="PositionId">The controller's position ID (e.g. "SAN"), if connected and their position has one.</param>
public sealed record SessionInfo(bool Connected, string? Callsign, bool CanTransmit = false, string? PositionId = null);

/// <summary>Who the controller is on the network changed: they connected or disconnected, or their position did.</summary>
public sealed record SessionChanged(SessionInfo Session);
