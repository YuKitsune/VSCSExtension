using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Atis.Messages;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Core.Atis;

/// <summary>
/// The ATIS monitor: the voice ATISes on the air (the controller's own, then the others within visibility range), and
/// listening to any one of them. Only one ATIS is received at a time, because there is one ATIS monitor. Follows the
/// provider's <see cref="AtisStateChanged"/>, and publishes <see cref="AtisMonitorsChanged"/>.
/// </summary>
/// <remarks>
/// <para>
/// Listening to an ATIS is neither a call nor a transmission: it is a receive-only radio of its own, apart from the
/// lines and the frequencies.
/// </para>
/// <para>
/// When the ATIS chosen here is on the air but the monitor receives something else, the monitor is pointed back at it:
/// in vatSys, each new version of the controller's first ATIS points the monitor back at that one. When the ATIS chosen
/// goes off the air, the monitor stops listening. Until an ATIS is chosen here, the monitor is left as it is.
/// </para>
/// </remarks>
public sealed class AtisMonitorService : IDisposable
{
    readonly IAtisProvider _atis;
    readonly IMessageBus _bus;
    readonly ILogger _logger;
    readonly IDisposable _subscription;

    // One change to the monitor at a time
    readonly SemaphoreSlim _step = new(1, 1);

    // The fields below, from any thread
    readonly object _gate = new();
    AtisStateChanged _state = new([], null); // As the provider last said, with what this has done since
    string? _chosen; // The callsign of the ATIS chosen here, or null
    IReadOnlyList<AtisMonitor> _monitors = [];

    public AtisMonitorService(IAtisProvider atis, IMessageBus bus, ILogger<AtisMonitorService> logger)
    {
        _atis = atis;
        _bus = bus;
        _logger = logger;
        _subscription = bus.Subscribe<AtisStateChanged>(changed => _ = OnStateChanged(changed));
    }

    /// <summary>Every ATIS the controller can listen to now, and whether it is received.</summary>
    public IReadOnlyList<AtisMonitor> GetMonitors()
    {
        lock (_gate)
        {
            return _monitors;
        }
    }

    /// <summary>Listens to the ATIS, instead of any other. An ATIS no longer on the air is ignored.</summary>
    public async Task Listen(string callsign, CancellationToken cancellationToken)
    {
        await _step.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Find(State(), callsign) is not { } station)
            {
                return;
            }

            lock (_gate)
            {
                _chosen = station.Callsign;
            }

            await _atis.Listen(station, cancellationToken).ConfigureAwait(false);
            Update(state => state with { ReceiveFrequency = station.Frequency });
        }
        finally
        {
            _step.Release();
        }
    }

    /// <summary>Stops listening to the ATIS received.</summary>
    public async Task StopListening(CancellationToken cancellationToken)
    {
        await _step.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_gate)
            {
                _chosen = null;
            }

            await _atis.StopListening(cancellationToken).ConfigureAwait(false);
            Update(state => state with { ReceiveFrequency = null });
        }
        finally
        {
            _step.Release();
        }
    }

    // Keeps the monitor on the ATIS chosen, as the ATISes and the monitor change
    async Task OnStateChanged(AtisStateChanged changed)
    {
        await _step.WaitAsync().ConfigureAwait(false);
        try
        {
            Update(_ => changed);

            string? chosen;
            lock (_gate)
            {
                chosen = _chosen;
            }

            if (chosen is null)
            {
                return;
            }

            if (Find(changed, chosen) is not { } station)
            {
                // Gone off the air
                lock (_gate)
                {
                    _chosen = null;
                }

                await _atis.StopListening(CancellationToken.None).ConfigureAwait(false);
                Update(state => state with { ReceiveFrequency = null });
            }
            else if (changed.ReceiveFrequency != station.Frequency)
            {
                // Something else took the monitor: take it back
                await _atis.Listen(station, CancellationToken.None).ConfigureAwait(false);
                Update(state => state with { ReceiveFrequency = station.Frequency });
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not keep the ATIS monitor on the ATIS chosen");
        }
        finally
        {
            _step.Release();
        }
    }

    AtisStateChanged State()
    {
        lock (_gate)
        {
            return _state;
        }
    }

    static AtisStation? Find(AtisStateChanged state, string callsign) =>
        state.Stations.FirstOrDefault(s => string.Equals(s.Callsign, callsign, StringComparison.OrdinalIgnoreCase));

    // Changes the state, and publishes the monitors if they changed
    void Update(Func<AtisStateChanged, AtisStateChanged> change)
    {
        IReadOnlyList<AtisMonitor> monitors;
        lock (_gate)
        {
            _state = change(_state);
            var received = Received(_state, _chosen);
            monitors = _state.Stations
                .Select(s => new AtisMonitor(s.Callsign, s.Aerodrome, ReferenceEquals(s, received)))
                .ToList();
            if (monitors.SequenceEqual(_monitors))
            {
                return;
            }

            _monitors = monitors;
        }

        _bus.Publish(new AtisMonitorsChanged(monitors));
    }

    // The station received: the one chosen, or else (when the monitor was turned on elsewhere, such as vatSys's own Monitor
    // ATIS key) the first on the monitor's frequency
    static AtisStation? Received(AtisStateChanged state, string? chosen)
    {
        if (state.ReceiveFrequency is not { } frequency)
        {
            return null;
        }

        if (chosen is not null && Find(state, chosen) is { } station && station.Frequency == frequency)
        {
            return station;
        }

        return state.Stations.FirstOrDefault(s => s.Frequency == frequency);
    }

    /// <summary>Stops following the ATISes, and stops listening to the ATIS chosen here.</summary>
    public void Dispose()
    {
        _subscription.Dispose();
        string? chosen;
        lock (_gate)
        {
            chosen = _chosen;
            _chosen = null;
        }

        if (chosen is not null)
        {
            _ = StopListening();
        }
    }

    // Stops listening, and logs rather than throws if it cannot
    async Task StopListening()
    {
        try
        {
            await _atis.StopListening(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not stop the ATIS monitor");
        }
    }
}
