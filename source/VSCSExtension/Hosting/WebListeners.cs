using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace VSCSExtension.Hosting;

/// <summary>
/// The sockets the web server listens on: this computer only, or every network while access from other devices is on.
/// Each connection accepted goes to the web server.
/// </summary>
/// <remarks>
/// Apart from the web server, so that <see cref="RemoteAccess"/> can turn listening on the network on and off without
/// the web server (which needs <see cref="Core.Remote.RemoteHub"/>, which needs remote access).
/// </remarks>
sealed class WebListeners(ExtensionSettings settings, ILogger<WebListeners> logger) : IDisposable
{
    const int MaxConnections = 64;

    readonly CancellationTokenSource _stopping = new();
    readonly object _listenersLock = new();
    readonly SemaphoreSlim _connections = new(MaxConnections, MaxConnections);

    List<TcpListener> _listeners = [];
    Func<TcpClient, Task> _accept = _ => Task.CompletedTask;

    /// <summary>The address the UI is served at on this computer.</summary>
    public string LocalUrl => $"http://localhost:{settings.Port}/";

    /// <summary>Other devices on the network can open the UI.</summary>
    public bool ListeningOnNetwork { get; private set; }

    /// <summary>
    /// Starts listening, handing each connection to <paramref name="accept"/>: on the network if access from other
    /// devices is on, otherwise on this computer only. Returns a warning to show the controller if it cannot listen on
    /// the network (it then listens on this computer only), otherwise null.
    /// </summary>
    public string? Start(Func<TcpClient, Task> accept)
    {
        _accept = accept;
        string? error = null;
        if (settings.AllowRemoteAccess && TryListenOnNetwork(out error))
        {
            return null;
        }

        lock (_listenersLock)
        {
            _listeners = StartListeners(IPAddress.Loopback, IPAddress.IPv6Loopback);
        }

        logger.LogInformation("Serving the VSCS at {Url}", LocalUrl);
        return settings.AllowRemoteAccess
            ? $"The VSCS can only be opened on this computer: it cannot listen on the network ({error})."
            : null;
    }

    /// <summary>
    /// Listens on every network, as well as this computer, if it is not already. Returns false, with the reason, if the
    /// port cannot be opened (another program uses it, say).
    /// </summary>
    public bool TryListenOnNetwork(out string? error)
    {
        error = null;
        lock (_listenersLock)
        {
            if (ListeningOnNetwork)
            {
                return true;
            }

            // The loopback listeners hold the port, so let it go first. Connected UIs keep their connections.
            var previous = _listeners;
            StopListeners(previous);

            try
            {
                // Both IPv4 and IPv6, on every network, this computer included
                var listener = new TcpListener(IPAddress.IPv6Any, settings.Port);
                listener.Server.DualMode = true;
                listener.Start();
                _listeners = [listener];
                _ = AcceptLoop(listener);
            }
            catch (SocketException ex)
            {
                logger.LogWarning(ex, "Cannot listen on the network");
                error = ex.Message;
                if (previous.Count > 0)
                {
                    _listeners = StartListeners(IPAddress.Loopback, IPAddress.IPv6Loopback);
                }

                return false;
            }

            ListeningOnNetwork = true;
        }

        logger.LogInformation("Serving the VSCS on the network, on port {Port}", settings.Port);
        return true;
    }

    /// <summary>Stops listening on the network, and listens on this computer only.</summary>
    public void StopListeningOnNetwork()
    {
        lock (_listenersLock)
        {
            if (!ListeningOnNetwork)
            {
                return;
            }

            StopListeners(_listeners);
            _listeners = StartListeners(IPAddress.Loopback, IPAddress.IPv6Loopback);
            ListeningOnNetwork = false;
        }

        logger.LogInformation("Serving the VSCS on this computer only, at {Url}", LocalUrl);
    }

    List<TcpListener> StartListeners(params IPAddress[] addresses)
    {
        var listeners = new List<TcpListener>();
        foreach (var address in addresses)
        {
            var listener = new TcpListener(address, settings.Port);
            try
            {
                listener.Start();
            }
            catch (SocketException ex) when (address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                // A computer without IPv6. The browser falls back to 127.0.0.1.
                logger.LogDebug(ex, "Cannot listen on {Address}", address);
                continue;
            }

            listeners.Add(listener);
            _ = AcceptLoop(listener);
        }

        return listeners;
    }

    static void StopListeners(IEnumerable<TcpListener> listeners)
    {
        foreach (var listener in listeners)
        {
            try
            {
                listener.Stop();
            }
            catch (SocketException)
            {
                // Already stopped
            }
        }
    }

    async Task AcceptLoop(TcpListener listener)
    {
        while (!_stopping.IsCancellationRequested)
        {
            TcpClient tcpClient;
            try
            {
                tcpClient = await listener.AcceptTcpClientAsync();
            }
            catch (Exception) when (_stopping.IsCancellationRequested || !listener.Server.IsBound)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                // The listener was stopped (to listen on the network instead)
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Cannot accept a connection");
                continue;
            }

            if (!_connections.Wait(0))
            {
                tcpClient.Close();
                continue;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await _accept(tcpClient);
                }
                finally
                {
                    _connections.Release();
                }
            });
        }
    }

    public void Dispose()
    {
        _stopping.Cancel();
        lock (_listenersLock)
        {
            StopListeners(_listeners);
            _listeners = [];
        }
    }
}
