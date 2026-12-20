using vatsys;
using VSCSExtension.Core.Session;

namespace VSCSExtension.VatSys;

/// <summary>
/// The controller's connection to VATSIM, from vatSys.
/// </summary>
sealed class VatSysSessionProvider : ISessionProvider, IDisposable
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
        Network.Connected += OnConnectionChanged;
        Network.Disconnected += OnConnectionChanged;
        Network.ValidATCChanged += OnConnectionChanged;
        
        Refresh();
    }

    public SessionInfo GetSession()
    {
        lock (_gate)
        {
            return _session;
        }
    }

    void OnConnectionChanged(object? sender, EventArgs e)
    {
        Refresh();
    }

    void Refresh()
    {
        var connected = Network.IsConnected;
        var session = new SessionInfo(connected, connected ? Network.Callsign : null, connected && Network.ValidATC);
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

        Network.Connected -= OnConnectionChanged;
        Network.Disconnected -= OnConnectionChanged;
        Network.ValidATCChanged -= OnConnectionChanged;
    }

    // StopAsync normally stops the provider first, on the UI thread
    public void Dispose()
    {
        VatSysThread.Run(Stop);
    }
}
