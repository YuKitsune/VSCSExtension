using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Coordination.Messages;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Core.Coordination.Atis;

/// <summary>
/// A key for each voice ATIS on the air, which listens to it: the controller's own and the others within visibility
/// range. Only one ATIS is heard at a time, because there is one ATIS monitor. Pressing the key of the ATIS heard stops
/// it. Publishes <see cref="ProviderLinesChanged"/>.
/// </summary>
/// <remarks>
/// <para>
/// The keys are lines of type <see cref="LineType.AtisMonitor"/>, connected while their ATIS is heard. Their ID is the
/// ATIS's callsign.
/// </para>
/// <para>
/// Every 250 ms the monitor is made to listen to the ATIS chosen, whatever happened in between: in vatSys, each new
/// version of the controller's first ATIS points the monitor back at that one. When the ATIS chosen goes off the air,
/// the monitor stops listening. Until an ATIS is chosen here, the monitor is left as it is. If following the ATISes
/// fails, the keys go and it stops trying until the extension restarts, so the same fault does not repeat every tick.
/// </para>
/// </remarks>
public sealed class AtisMonitorService : ICoordinationProvider, IStartable, IDisposable
{
    /// <summary>The provider's ID, in the keys' <see cref="LineKey"/>.</summary>
    public const string ProviderId = "atis";

    static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(250);

    readonly IAtisProvider _atis;
    readonly IMessageBus _bus;
    readonly TimeProvider _time;
    readonly ILogger _logger;

    // One step (a tick or a key press) at a time: each reads the ATISes, then changes the monitor
    readonly SemaphoreSlim _step = new(1, 1);

    // The fields below, from any thread
    readonly object _gate = new();
    ITimer? _timer;
    string? _chosen; // The callsign of the ATIS chosen with the keys, or null. Changed only during a step, or by Dispose.
    bool _failed;
    bool _disposed;
    IReadOnlyList<CoordinationLine> _lines = [];

    public AtisMonitorService(IAtisProvider atis, IMessageBus bus, TimeProvider time, ILogger<AtisMonitorService> logger)
    {
        _atis = atis;
        _bus = bus;
        _time = time;
        _logger = logger;
    }

    public string Id => ProviderId;

    /// <summary>Starts following the ATISes.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _timer ??= _time.CreateTimer(_ => _ = Tick(), null, TimeSpan.Zero, TickInterval);
        }
    }

    public IReadOnlyList<CoordinationLine> GetLines()
    {
        lock (_gate)
        {
            return _lines;
        }
    }

    /// <summary>Listens to the ATIS, instead of any other. An ATIS no longer on the air is ignored.</summary>
    public Task Call(string lineId, CancellationToken cancellationToken) => Choose(lineId, cancellationToken);

    /// <summary>An ATIS never calls: nothing to answer.</summary>
    public Task Answer(string lineId, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Stops listening to the ATIS heard, whichever key it is pressed on.</summary>
    public Task HangUp(string lineId, CancellationToken cancellationToken) => Choose(null, cancellationToken);

    async Task Choose(string? callsign, CancellationToken cancellationToken)
    {
        await _step.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Running())
            {
                throw new InvalidOperationException("The ATIS monitor is not available");
            }

            var state = await _atis.GetState(cancellationToken).ConfigureAwait(false);
            if (callsign is null)
            {
                SetChosen(null);
                await _atis.StopListening(cancellationToken).ConfigureAwait(false);
                state = state with { Heard = null };
            }
            else if (Find(state, callsign) is { } station)
            {
                SetChosen(station.Callsign);
                await _atis.Listen(station, cancellationToken).ConfigureAwait(false);
                state = state with { Heard = station.Frequency };
            }

            Publish(state);
        }
        finally
        {
            _step.Release();
        }
    }

    async Task Tick()
    {
        // A key press is changing the monitor: it publishes what it did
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
                    state = state with { Heard = null };
                }
                else if (state.Heard != station.Frequency)
                {
                    // Something else took the monitor: take it back
                    await _atis.Listen(station, CancellationToken.None).ConfigureAwait(false);
                    state = state with { Heard = station.Frequency };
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

    // Turns the keys off until the extension restarts, and says why once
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

        _logger.LogError(ex, "The ATIS monitor keys are off until vatSys restarts");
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
        var heard = Heard(state, Chosen());
        var lines = state.Stations.Select(s => ToLine(s, ReferenceEquals(s, heard))).ToList();

        lock (_gate)
        {
            if (Same(lines, _lines))
            {
                return;
            }

            _lines = lines;
        }

        _bus.Publish(new ProviderLinesChanged(ProviderId));
    }

    // The station heard: the one chosen, or else (when the monitor was turned on elsewhere, such as vatSys's own Monitor
    // ATIS key) the first on the monitor's frequency
    static AtisStation? Heard(AtisState state, string? chosen)
    {
        if (state.Heard is not { } frequency)
        {
            return null;
        }

        if (chosen is not null && Find(state, chosen) is { } station && station.Frequency == frequency)
        {
            return station;
        }

        return state.Stations.FirstOrDefault(s => s.Frequency == frequency);
    }

    // The key shows only the aerodrome
    static CoordinationLine ToLine(AtisStation station, bool heard) => new(
        new LineKey(ProviderId, station.Callsign),
        [station.Aerodrome],
        station.Callsign,
        LineType.AtisMonitor,
        heard ? LineState.Connected : LineState.Idle,
        Available: true,
        Facility.Atis);

    static bool Same(IReadOnlyList<CoordinationLine> a, IReadOnlyList<CoordinationLine> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            // A record compares its label by reference, so compare the label's text
            if (a[i] with { Label = b[i].Label } != b[i] || !a[i].Label.SequenceEqual(b[i].Label))
            {
                return false;
            }
        }

        return true;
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
