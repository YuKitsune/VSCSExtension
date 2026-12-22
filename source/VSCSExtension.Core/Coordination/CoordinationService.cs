using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using VSCSExtension.Core.Coordination.Messages;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Core.Coordination;

/// <summary>
/// Puts the lines of all the <see cref="ICoordinationProvider"/>s together, and sends each command to the provider
/// that owns the line. The UI only talks to this service, so providers can be added or replaced without changing it.
/// Follows the providers' <see cref="ProviderLinesChanged"/>, and publishes <see cref="LinesChanged"/>,
/// <see cref="LineDialled"/>, <see cref="LineCallStarted"/> and <see cref="LineCallEnded"/>.
/// </summary>
/// <remarks>
/// The calls are screened (<see cref="CallScreener"/>) before the lines are published: a call to reject never shows,
/// and is hung up through its provider. A line whose call the other end rejected shows as busy for a while.
/// </remarks>
public sealed class CoordinationService : IDisposable
{
    readonly Dictionary<string, ICoordinationProvider> _providers;
    readonly IDirectAccessLayout _layout;
    readonly IMessageBus _bus;
    readonly TimeProvider _time;
    readonly ILogger _logger;
    readonly IDisposable _subscription;

    readonly object _gate = new();
    readonly CallScreener _screener = new();
    readonly ITimer _busyEnds;
    bool _lineCall; // LineCallStarted was published, and LineCallEnded not yet

    /// <param name="providers">The providers of the lines.</param>
    /// <param name="bus">Where the providers' lines changing come from, and the lines and line calls are published.</param>
    /// <param name="time">Times the calls, for the busy lines. By default, the system clock.</param>
    /// <param name="logger">Logs the calls that cannot be rejected.</param>
    /// <param name="layout">Arranges the lines into direct access tabs. By default, a tab of each page of vatSys's own
    /// VSCS.</param>
    public CoordinationService(
        IEnumerable<ICoordinationProvider> providers,
        IMessageBus bus,
        TimeProvider? time = null,
        ILogger<CoordinationService>? logger = null,
        IDirectAccessLayout? layout = null)
    {
        _bus = bus;
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _layout = layout ?? new VatSysPagesLayout();
        _providers = new Dictionary<string, ICoordinationProvider>(StringComparer.Ordinal);
        foreach (var provider in providers)
        {
            if (_providers.ContainsKey(provider.Id))
            {
                throw new ArgumentException($"Two coordination providers have the ID {provider.Id}", nameof(providers));
            }

            _providers.Add(provider.Id, provider);
        }

        // The calls there already are not screened
        _screener.Update(GetProviderLines(), _time.GetUtcNow());
        _busyEnds = _time.CreateTimer(_ => Refresh(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        _subscription = bus.Subscribe<ProviderLinesChanged>(m =>
        {
            if (_providers.ContainsKey(m.ProviderId)) Refresh();
        });
    }

    /// <summary>
    /// The lines of all the providers, in the order the providers were registered, as the controller sees them: the
    /// calls being rejected are idle, and the lines whose calls were rejected busy. A provider that fails is left out,
    /// so that one provider cannot stop the others from showing.
    /// </summary>
    public IReadOnlyList<CoordinationLine> GetLines()
    {
        var lines = GetProviderLines();
        lock (_gate)
        {
            return _screener.Show(lines);
        }
    }

    List<CoordinationLine> GetProviderLines()
    {
        var lines = new List<CoordinationLine>();
        foreach (var provider in _providers.Values)
        {
            try
            {
                lines.AddRange(provider.GetLines());
            }
            catch
            {
                // Leave this provider's lines out. The provider reports its own errors.
            }
        }

        return lines;
    }

    /// <summary>
    /// The direct access tabs for <paramref name="lines"/> (by default, <see cref="GetLines"/>), with every key at its
    /// cell. Changes when the lines do.
    /// </summary>
    public IReadOnlyList<DirectAccessTab> GetTabs(IReadOnlyList<CoordinationLine>? lines = null)
    {
        lines ??= GetLines();
        return DirectAccessPlacement.Place(_layout.GetTabs(lines), lines);
    }

    /// <summary>Calls the other end of an idle line, as the controller does from the VSCS.</summary>
    public Task Call(LineKey key, CancellationToken cancellationToken)
    {
        var provider = GetProvider(key);
        // Before the line changes, so the call history counts the call as outgoing
        _bus.Publish(new LineDialled(key));
        return provider.Call(key.Id, cancellationToken);
    }

    public Task Answer(LineKey key, CancellationToken cancellationToken)
    {
        return GetProvider(key).Answer(key.Id, cancellationToken);
    }

    /// <summary>Ends the call on a line, or stops calling.</summary>
    public Task HangUp(LineKey key, CancellationToken cancellationToken)
    {
        var provider = GetProvider(key);
        lock (_gate)
        {
            _screener.HungUp(key);
        }

        return provider.HangUp(key.Id, cancellationToken);
    }

    /// <summary>
    /// Ends the calls going on: connected or outgoing. This is the END key. The calls in the queue keep ringing, to be
    /// answered next.
    /// </summary>
    public async Task HangUpAll(CancellationToken cancellationToken)
    {
        foreach (var line in GetLines().Where(l => l.State is LineState.Connected or LineState.Outgoing))
        {
            await HangUp(line.Key, cancellationToken);
        }
    }

    ICoordinationProvider GetProvider(LineKey key)
    {
        return _providers.TryGetValue(key.Provider, out var provider)
            ? provider
            : throw new KeyNotFoundException($"No coordination provider has the ID {key.Provider}");
    }

    // On the bus loop, or the busy timer's thread. Screens the calls, and publishes the lines as the controller sees
    // them, then rejects the calls to reject.
    void Refresh()
    {
        IReadOnlyList<LineKey> reject;
        lock (_gate)
        {
            // Read under _gate too, so that two refreshes cannot take in the lines out of order
            var lines = GetProviderLines();
            var now = _time.GetUtcNow();
            reject = _screener.Update(lines, now);
            var shown = _screener.Show(lines);
            FollowLineCall(shown);
            // Under _gate, so the lines are published in the order they changed
            _bus.Publish(new LinesChanged(shown, GetTabs(shown)));

            var busyEnd = _screener.NextBusyEnd;
            _busyEnds.Change(
                busyEnd is { } end ? Max(end - now, TimeSpan.Zero) : Timeout.InfiniteTimeSpan,
                Timeout.InfiniteTimeSpan);
        }

        foreach (var key in reject)
        {
            _ = Reject(key);
        }
    }

    static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    async Task Reject(LineKey key)
    {
        try
        {
            _logger.LogInformation("Rejecting the call on {Line}", key);
            await GetProvider(key).HangUp(key.Id, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cannot reject the call on {Line}", key);
        }
    }

    // A line call is on while a hotline or coldline is connected. Under _gate.
    void FollowLineCall(IReadOnlyList<CoordinationLine> lines)
    {
        var lineCall = lines.Any(l => l.Type is LineType.Hotline or LineType.Coldline && l.State == LineState.Connected);
        if (lineCall == _lineCall) return;
        _lineCall = lineCall;
        if (lineCall) _bus.Publish(new LineCallStarted());
        else _bus.Publish(new LineCallEnded());
    }

    public void Dispose()
    {
        _subscription.Dispose();
        _busyEnds.Dispose();
    }
}
