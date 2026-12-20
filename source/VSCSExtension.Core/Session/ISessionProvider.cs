namespace VSCSExtension.Core.Session;

/// <summary>
/// Who the controller is on the network.
/// </summary>
/// <param name="Connected">The controller is connected to the network.</param>
/// <param name="Callsign">The controller's callsign, if connected.</param>
public sealed record SessionInfo(bool Connected, string? Callsign);

public interface ISessionProvider
{
    SessionInfo GetSession();

    /// <summary>Raised when the session changes. Can be raised on any thread.</summary>
    event EventHandler? SessionChanged;
}
