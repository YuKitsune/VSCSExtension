using Microsoft.Extensions.Logging;
using vatsys;
using VSCSExtension.Core;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Session;
using VSCSExtension.Core.Session.Messages;

namespace VSCSExtension.VatSys;

/// <summary>
/// The controller's connection to VATSIM, from vatSys. Publishes <see cref="SessionChanged"/>,
/// <see cref="NetworkDisconnected"/> and <see cref="AfvDisconnected"/> when vatSys disconnects.
/// </summary>
sealed class VatSysSessionProvider(IMessageBus bus, ILogger<VatSysSessionProvider> logger) 
    : ISessionProvider, IStartable, IDisposable
{
    readonly object _gate = new();
    SessionInfo _session = new(false, null);
    bool _started;

    /// <summary>Starts following the connection. Call on vatSys's UI thread.</summary>
    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        Network.Connected += OnChanged;
        Network.Disconnected += OnChanged;
        Network.Disconnected += OnNetworkDisconnected;
        AFV.Disconnected += OnAfvDisconnected;
        Network.ValidATCChanged += OnChanged;
        Refresh();
    }

    public SessionInfo GetSession()
    {
        lock (_gate)
        {
            return _session;
        }
    }

    // vatSys's events: vatSys must never see an exception
    void OnChanged(object? sender, EventArgs e)
    {
        try
        {
            Refresh();
        }
        catch (Exception ex)
        {
            logger.LogWarning("session refresh failed: {Error}", ex.GetType().Name);
        }
    }

    // Privacy: nothing recorded survives a disconnect
    void OnNetworkDisconnected(object? sender, EventArgs e) => bus.Publish(new NetworkDisconnected());

    void OnAfvDisconnected(object? sender, EventArgs e) => bus.Publish(new AfvDisconnected());

    void Refresh()
    {
        var connected = Network.IsConnected;
        var callsign = connected ? Network.Callsign : null;
        var session = new SessionInfo(connected, callsign, connected && Network.ValidATC, PositionIds.FindByCallsign(callsign));
        lock (_gate)
        {
            if (session == _session)
            {
                return;
            }

            _session = session;
        }

        bus.Publish(new SessionChanged(session));
    }

    /// <summary>Stops following the connection. Call on vatSys's UI thread.</summary>
    public void Stop()
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        Network.Connected -= OnChanged;
        Network.Disconnected -= OnChanged;
        Network.Disconnected -= OnNetworkDisconnected;
        AFV.Disconnected -= OnAfvDisconnected;
        Network.ValidATCChanged -= OnChanged;
    }

    public void Dispose()
    {
        VatSysThread.Run(Stop);
    }
}
