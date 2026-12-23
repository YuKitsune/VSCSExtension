namespace VSCSExtension.Core.Remote;

/// <summary>
/// Whether other devices on the network (a tablet, say) can open the UI, and the addresses they open it at.
/// </summary>
/// <param name="Enabled">The web server listens on the network.</param>
/// <param name="Urls">
/// The addresses of the UI on each of this computer's networks, with the access key. Empty when not enabled.
/// </param>
public sealed record RemoteAccessInfo(bool Enabled, IReadOnlyList<string> Urls);

/// <summary>Access to the UI from other devices on the network: its addresses, and turning it on and off.</summary>
public interface IRemoteAccess
{
    RemoteAccessInfo GetInfo();

    /// <summary>
    /// Makes a new access key and starts listening on the network, so a device that had an earlier QR code needs the
    /// new one. Throws if it cannot listen.
    /// </summary>
    Task<RemoteAccessInfo> Enable(CancellationToken cancellationToken);

    /// <summary>
    /// Stops listening on the network, and deletes the access key. Other devices' UIs are disconnected.
    /// </summary>
    Task<RemoteAccessInfo> Disable(CancellationToken cancellationToken);
}
