namespace VSCSExtension.Core.Session;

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

public interface ISessionProvider
{
    SessionInfo GetSession();

    /// <summary>Raised when the session changes. Can be raised on any thread.</summary>
    event EventHandler? SessionChanged;
}
