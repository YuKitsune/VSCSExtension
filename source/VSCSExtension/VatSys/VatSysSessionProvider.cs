using Microsoft.Extensions.Logging;
using vatsys;
using VatSysExtensions.Core;
using VSCSExtension.Core.Session;
using VSCSExtension.VatSys.Hooks;

namespace VSCSExtension.VatSys;

/// <summary>
/// The controller's connection to VATSIM, the pilot selected on the radar, and Request Break, from vatSys.
/// </summary>
sealed class VatSysSessionProvider(ILogger<VatSysSessionProvider> logger, IErrorWindow errorWindow)
    : ISessionProvider, IDisposable
{
    readonly object _gate = new();
    SessionInfo _session = new(false, null);
    bool _started;

    // vatSys's Request Break has no public API: it is reached by reflection, if this vatSys has what is needed
    volatile bool _requestBreak;

    public event EventHandler? SessionChanged;

    /// <summary>Starts following the connection and the selected track. Call on vatSys's UI thread.</summary>
    public void Start()
    {
        if (_started)
            return;

        _started = true;
        Network.Connected += OnChanged;
        Network.Disconnected += OnChanged;
        Network.ValidATCChanged += OnChanged;
        // The selected track can only be read on vatSys's UI thread, so it is kept here as it changes
        MMI.SelectedTrackChanged += OnChanged;
        MMI.SelectedGroundTrackChanged += OnChanged;

        var missing = VatSysBridge.ValidateRequestBreak();
        if (missing is null)
        {
            _requestBreak = true;
        }
        else
        {
            // AFK still keeps your calls; it just cannot request a break
            errorWindow.ShowError(logger,
                $"AFK cannot turn on Request Break with vatSys {VatSysBridge.VatSysVersion} ({missing}). It still keeps your calls.");
        }

        Refresh();
    }

    public SessionInfo GetSession()
    {
        lock (_gate)
        {
            return _session;
        }
    }

    public bool? RequestBreak
    {
        get
        {
            if (!_requestBreak) return null;
            try
            {
                return VatSysBridge.CanRequestBreak() ? VatSysBridge.RequestBreakOn() : null;
            }
            catch (Exception ex)
            {
                RequestBreakFailed(ex);
                return null;
            }
        }
    }

    // vatSys has no setter: the Tools menu's Request Break item toggles it
    public Task SetRequestBreak(bool on, CancellationToken cancellationToken) => VatSysThread.Run(() =>
    {
        try
        {
            if (RequestBreak is { } current && current != on)
            {
                VatSysBridge.ToggleRequestBreak();
            }
        }
        catch (Exception ex)
        {
            RequestBreakFailed(ex);
        }
    });

    // Stops using Request Break, and says so once, rather than failing each time AFK looks at it
    void RequestBreakFailed(Exception ex)
    {
        if (!_requestBreak) return;
        _requestBreak = false;
        errorWindow.ShowError(logger, "AFK stopped following Request Break. It still keeps your calls.", ex);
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
        var session = new SessionInfo(
            connected,
            connected ? Network.Callsign : null,
            connected && Network.ValidATC,
            SelectedPilot());
        lock (_gate)
        {
            if (session == _session) return;
            _session = session;
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    static SelectedPilot? SelectedPilot()
    {
        var pilot = (MMI.SelectedTrack ?? MMI.SelectedGroundTrack)?.GetPilot();
        return pilot is null || string.IsNullOrEmpty(pilot.Callsign)
            ? null
            : new SelectedPilot(pilot.Callsign, string.IsNullOrWhiteSpace(pilot.RealName) ? null : pilot.RealName);
    }

    /// <summary>Stops following the connection. Call on vatSys's UI thread.</summary>
    public void Stop()
    {
        if (!_started)
            return;

        _started = false;
        _requestBreak = false;

        Network.Connected -= OnChanged;
        Network.Disconnected -= OnChanged;
        Network.ValidATCChanged -= OnChanged;
        MMI.SelectedTrackChanged -= OnChanged;
        MMI.SelectedGroundTrackChanged -= OnChanged;
    }

    // StopAsync normally stops the provider first, on the UI thread
    public void Dispose()
    {
        VatSysThread.Run(Stop);
    }
}
