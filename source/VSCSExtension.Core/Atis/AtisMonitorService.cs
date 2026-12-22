using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Atis.Messages;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Core.Atis;

/// <summary>
/// The ATIS monitor: a button for each voice ATIS on the air, which listens to it, for the controller's own ATISes and
/// the others within visibility range. Only one ATIS is received at a time, because there is one ATIS monitor. Publishes
/// <see cref="AtisMonitorsChanged"/>.
/// </summary>
/// <remarks>
/// <para>
/// Listening to an ATIS is neither a call nor a transmission: it is a receive-only radio of its own, apart from the
/// lines and the frequencies.
/// </para>
/// <para>
/// Every 250 ms the monitor is made to listen to the ATIS chosen, whatever happened in between: in vatSys, each new
/// version of the controller's first ATIS points the monitor back at that one. When the ATIS chosen goes off the air,
/// the monitor stops listening. Until an ATIS is chosen here, the monitor is left as it is. If following the ATISes
/// fails, the buttons go and it stops trying until the extension restarts, so the same fault does not repeat every
/// tick.
/// </para>
/// </remarks>
public sealed class AtisMonitorService : IStartable, IDisposable
{
    static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(250);

    readonly IAtisProvider _atis;
    readonly IMessageBus _bus;
    readonly TimeProvider _time;
    readonly ILogger _logger;

    // One step (a tick or a command) at a time: each reads the ATISes, then changes the monitor
    readonly SemaphoreSlim _step = new(1, 1);

    // The fields below, from any thread
    readonly object _gate = new();
    ITimer? _timer;
    string? _chosen; // The callsign of the ATIS chosen here, or null. Changed only during a step, or by Dispose.
    bool _failed;
    bool _disposed;
    IReadOnlyList<AtisMonitor> _monitors = [];

    public AtisMonitorService(IAtisProvider atis, IMessageBus bus, TimeProvider time, ILogger<AtisMonitorService> logger)
    {
        _atis = atis;
        _bus = bus;
        _time = time;
        _logger = logger;
    }

    /// <summary>Starts following the ATISes.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _timer ??= _time.CreateTimer(_ => _ = Tick(), null, TimeSpan.Zero, TickInterval);
        }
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
            ThrowIfNotRunning();
            var state = await _atis.GetState(cancellationToken).ConfigureAwait(false);
            if (Find(state, callsign) is { } station)
            {
                SetChosen(station.Callsign);
                await _atis.Listen(station, cancellationToken).ConfigureAwait(false);
                state = state with { ReceiveFrequency = station.Frequency };
            }

            Publish(state);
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
            ThrowIfNotRunning();
            var state = await _atis.GetState(cancellationToken).ConfigureAwait(false);
            SetChosen(null);
            await _atis.StopListening(cancellationToken).ConfigureAwait(false);
            Publish(state with { ReceiveFrequency = null });
        }
        finally
        {
            _step.Release();
        }
    }

    async Task Tick()
    {
        // A command is changing the monitor: it publishes what it did
        if (!await _step.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            if (!Running())
            {
                return;
            }

            var state = await _atis.GetState(CancellationToken.None).ConfigureAwait(false);
            if (!Running())
            {
                return;
            }

            if (Chosen() is { } chosen)
            {
                var station = Find(state, chosen);
                if (station is null)
                {
                    // Gone off the air
                    SetChosen(null);
                    await _atis.StopListening(CancellationToken.None).ConfigureAwait(false);
                    state = state with { ReceiveFrequency = null };
                }
                else if (state.ReceiveFrequency != station.Frequency)
                {
                    // Something else took the monitor: take it back
                    await _atis.Listen(station, CancellationToken.None).ConfigureAwait(false);
                    state = state with { ReceiveFrequency = station.Frequency };
                }
            }

            Publish(state);
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
        finally
        {
            _step.Release();
        }
    }

    bool Running()
    {
        lock (_gate)
        {
            return !_failed && !_disposed;
        }
    }

    void ThrowIfNotRunning()
    {
        if (!Running())
        {
            throw new InvalidOperationException("The ATIS monitor is not available");
        }
    }

    string? Chosen()
    {
        lock (_gate)
        {
            return _chosen;
        }
    }

    void SetChosen(string? callsign)
    {
        lock (_gate)
        {
            _chosen = callsign;
        }
    }

    // Turns the buttons off until the extension restarts, and says why once
    void Fail(Exception ex)
    {
        string? chosen;
        lock (_gate)
        {
            _failed = true;
            _timer?.Dispose();
            chosen = _chosen;
            _chosen = null;
        }

        _logger.LogError(ex, "The ATIS monitor is off until vatSys restarts");
        if (chosen is not null)
        {
            _ = StopQuietly();
        }

        Publish(AtisState.None);
    }

    async Task StopQuietly()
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

    static AtisStation? Find(AtisState state, string callsign) =>
        state.Stations.FirstOrDefault(s => string.Equals(s.Callsign, callsign, StringComparison.OrdinalIgnoreCase));

    void Publish(AtisState state)
    {
        var received = Received(state, Chosen());
        var monitors = state.Stations
            .Select(s => new AtisMonitor(s.Callsign, s.Aerodrome, ReferenceEquals(s, received)))
            .ToList();

        lock (_gate)
        {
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
    static AtisStation? Received(AtisState state, string? chosen)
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
        string? chosen;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _timer?.Dispose();
            chosen = _chosen;
            _chosen = null;
        }

        if (chosen is not null)
        {
            _ = StopQuietly();
        }
    }
}
