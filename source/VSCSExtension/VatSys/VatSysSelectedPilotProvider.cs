using Microsoft.Extensions.Logging;
using vatsys;
using VSCSExtension.Core;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Radar;
using VSCSExtension.Core.Radar.Messages;

namespace VSCSExtension.VatSys;

/// <summary>
/// The pilot of the track selected on vatSys's radar, or its ground radar. Publishes <see cref="SelectedPilotChanged"/>.
/// </summary>
sealed class VatSysSelectedPilotProvider(IMessageBus bus, ILogger<VatSysSelectedPilotProvider> logger)
    : ISelectedPilotProvider, IStartable, IDisposable
{
    readonly object _gate = new();
    SelectedPilot? _pilot;
    bool _started;

    /// <summary>
    /// Starts following the selected track. Call on vatSys's UI thread: the selected track can only be read there, so it
    /// is kept here as it changes.
    /// </summary>
    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        MMI.SelectedTrackChanged += OnChanged;
        MMI.SelectedGroundTrackChanged += OnChanged;
        Refresh();
    }

    public SelectedPilot? GetSelectedPilot()
    {
        lock (_gate)
        {
            return _pilot;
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
            logger.LogWarning("selected pilot refresh failed: {Error}", ex.GetType().Name);
        }
    }

    void Refresh()
    {
        var track = (MMI.SelectedTrack ?? MMI.SelectedGroundTrack)?.GetPilot();
        var pilot = track is null || string.IsNullOrEmpty(track.Callsign)
            ? null
            : new SelectedPilot(track.Callsign, string.IsNullOrWhiteSpace(track.RealName) ? null : track.RealName);
        lock (_gate)
        {
            if (pilot == _pilot)
            {
                return;
            }

            _pilot = pilot;
        }

        bus.Publish(new SelectedPilotChanged(pilot));
    }

    /// <summary>Stops following the selected track. Call on vatSys's UI thread.</summary>
    public void Stop()
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        MMI.SelectedTrackChanged -= OnChanged;
        MMI.SelectedGroundTrackChanged -= OnChanged;
    }

    public void Dispose()
    {
        VatSysThread.Run(Stop);
    }
}
