using Microsoft.Extensions.Logging;
using vatsys;
using VSCSExtension.Core.Session;

namespace VSCSExtension.VatSys;

/// <summary>
/// The controller's connection to VATSIM, from vatSys.
/// </summary>
sealed class VatSysSessionProvider(ILogger<VatSysSessionProvider> logger) : ISessionProvider, IDisposable
{
    readonly object _gate = new();
    SessionInfo _session = new(false, null);
    bool _started;

    public event EventHandler? SessionChanged;

    /// <summary>Starts following the connection. Call on vatSys's UI thread.</summary>
    public void Start()
    {
        if (_started)
            return;

        _started = true;
        Network.Connected += OnChanged;
        Network.Disconnected += OnChanged;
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

    void Refresh()
    {
        var connected = Network.IsConnected;
        var callsign = connected ? Network.Callsign : null;
        var session = new SessionInfo(connected, callsign, connected && Network.ValidATC, PositionIds.FindByCallsign(callsign));
        lock (_gate)
        {
            if (session == _session) return;
            _session = session;
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops following the connection. Call on vatSys's UI thread.</summary>
    public void Stop()
    {
        if (!_started)
            return;

        _started = false;
        Network.Connected -= OnChanged;
        Network.Disconnected -= OnChanged;
        Network.ValidATCChanged -= OnChanged;
    }

    public void Dispose()
    {
        VatSysThread.Run(Stop);
    }
}
