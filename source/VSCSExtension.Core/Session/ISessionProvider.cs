namespace VSCSExtension.Core.Session;

/// <summary>The pilot selected on the radar.</summary>
/// <param name="Callsign">The aircraft's callsign.</param>
/// <param name="Name">The pilot's name, if known.</param>
public sealed record SelectedPilot(string Callsign, string? Name);

/// <summary>
/// Who the controller is on the network.
/// </summary>
/// <param name="Connected">The controller is connected to the network.</param>
/// <param name="Callsign">The controller's callsign, if connected.</param>
/// <param name="CanTransmit">
/// Connected as a controller, who may transmit on the frequencies. False for observers, who may only listen.
/// </param>
/// <param name="SelectedPilot">The pilot selected on the radar, or null. PLAY BACK highlights their calls.</param>
public sealed record SessionInfo(bool Connected, string? Callsign, bool CanTransmit = false, SelectedPilot? SelectedPilot = null);

public interface ISessionProvider
{
    SessionInfo GetSession();

    /// <summary>Raised when the session changes. Can be raised on any thread.</summary>
    event EventHandler? SessionChanged;

    /// <summary>
    /// Whether the controller's Request Break (vatSys's Tools menu) is on, or null when a break cannot be requested now
    /// (not connected as a controller, or not supported). Can be read on any thread.
    /// </summary>
    bool? RequestBreak { get; }

    /// <summary>Turns Request Break on or off. Does nothing while <see cref="RequestBreak"/> is null.</summary>
    Task SetRequestBreak(bool on, CancellationToken cancellationToken);
}
