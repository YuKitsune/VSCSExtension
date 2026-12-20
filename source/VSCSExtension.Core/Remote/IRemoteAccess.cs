namespace VSCSExtension.Core.Remote;

/// <summary>
/// Whether other devices on the network (a tablet, say) can open the UI, and the addresses they open it at.
/// </summary>
/// <param name="Enabled">The web server listens on the network.</param>
/// <param name="Urls">
/// The addresses of the UI on each of this computer's networks, with the access key. Empty when not enabled.
/// </param>
public sealed record RemoteAccessInfo(bool Enabled, IReadOnlyList<string> Urls);

/// <summary>Lets the UI show a QR code for other devices, and turn on access from the network.</summary>
public interface IRemoteAccess
{
    RemoteAccessInfo GetInfo();

    /// <summary>
    /// Sets up Windows to allow access from the network (which asks the controller for administrator permission), and
    /// starts listening on the network. Throws if that fails.
    /// </summary>
    Task<RemoteAccessInfo> Enable(CancellationToken cancellationToken);
}
