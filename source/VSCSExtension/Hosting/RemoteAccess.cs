using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Remote;
using VSCSExtension.Core.Remote.Messages;

namespace VSCSExtension.Hosting;

/// <summary>
/// Access to the UI from other devices on the network, such as a tablet that scans the QR code.
/// </summary>
/// <remarks>
/// The web server listens on vatSys's own sockets, so vatSys's firewall rule lets other devices in, and turning it on
/// changes nothing in Windows. Other devices need the access key, which the QR code's address carries. Publishes
/// <see cref="RemoteAccessChanged"/>.
/// </remarks>
sealed class RemoteAccess(ExtensionSettings settings, WebListeners listeners, IMessageBus bus) : IRemoteAccess
{
    public RemoteAccessInfo GetInfo()
    {
        if (!listeners.ListeningOnNetwork)
        {
            return new RemoteAccessInfo(false, []);
        }

        var key = Uri.EscapeDataString(settings.AccessKey);
        var urls = GetNetworkAddresses()
            .Select(address => $"http://{address}:{settings.Port}/?key={key}")
            .ToList();
        return new RemoteAccessInfo(true, urls);
    }

    public Task<RemoteAccessInfo> Enable(CancellationToken cancellationToken)
    {
        // A new key each time, made before listening so that no device gets in without one
        settings.AccessKey = ExtensionSettings.NewAccessKey();

        if (!listeners.TryListenOnNetwork(out var error))
        {
            settings.AccessKey = "";
            Publish();
            throw new InvalidOperationException($"The VSCS cannot listen on the network: {error}");
        }

        settings.AllowRemoteAccess = true;
        settings.Save();
        return Task.FromResult(Publish());
    }

    public Task<RemoteAccessInfo> Disable(CancellationToken cancellationToken)
    {
        listeners.StopListeningOnNetwork();
        settings.AllowRemoteAccess = false;
        settings.AccessKey = "";
        settings.Save();
        return Task.FromResult(Publish());
    }

    // The web server disconnects the other devices, which had the old key or none
    RemoteAccessInfo Publish()
    {
        var info = GetInfo();
        bus.Publish(new RemoteAccessChanged(info));
        return info;
    }

    /// <summary>
    /// This computer's IPv4 addresses on its networks, the most likely first: real adapters with a gateway (the home
    /// network) before virtual adapters (WSL, Hyper-V, VPNs).
    /// </summary>
    static IEnumerable<IPAddress> GetNetworkAddresses()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .Select(n => (Interface: n, Properties: n.GetIPProperties()))
            .OrderBy(n => IsVirtual(n.Interface) ? 1 : 0)
            .ThenBy(n => n.Properties.GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any)) ? 0 : 1)
            .SelectMany(n => n.Properties.UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork
                        && !IPAddress.IsLoopback(a)
                        && !a.ToString().StartsWith("169.254.", StringComparison.Ordinal))
            .Distinct();
    }

    static bool IsVirtual(NetworkInterface networkInterface)
    {
        var description = networkInterface.Description + " " + networkInterface.Name;
        return new[] { "Virtual", "Hyper-V", "vEthernet", "VMware", "VirtualBox", "WSL", "VPN", "TAP" }
            .Any(word => description.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
    }
}
