using VSCSExtension.Core.Coordination.Messages;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Core.Coordination;

/// <summary>
/// Puts the lines of all the <see cref="ICoordinationProvider"/>s together, and sends each command to the provider
/// that owns the line. The UI only talks to this service, so providers can be added or replaced without changing it.
/// Follows the providers' <see cref="ProviderLinesChanged"/>, and publishes <see cref="LinesChanged"/>,
/// <see cref="LineDialled"/>, <see cref="LineCallStarted"/> and <see cref="LineCallEnded"/>.
/// </summary>
public sealed class CoordinationService : IDisposable
{
    readonly Dictionary<string, ICoordinationProvider> _providers;
    readonly IDirectAccessLayout _layout;
    readonly IMessageBus _bus;
    bool _lineCall; // on the bus loop: LineCallStarted was published, and LineCallEnded not yet
    readonly IDisposable _subscription;

    /// <param name="providers">The providers of the lines.</param>
    /// <param name="bus">Where the providers' lines changing come from, and the lines and line calls are published.</param>
    /// <param name="layout">Arranges the lines into direct access tabs. By default, a tab of each page of vatSys's own
    /// VSCS.</param>
    public CoordinationService(
        IEnumerable<ICoordinationProvider> providers,
        IMessageBus bus,
        IDirectAccessLayout? layout = null)
    {
        _bus = bus;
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

        _subscription = bus.Subscribe<ProviderLinesChanged>(m =>
        {
            if (_providers.ContainsKey(m.ProviderId)) OnProviderLinesChanged();
        });
    }

    /// <summary>
    /// The lines of all the providers, in the order the providers were registered.
    /// A provider that fails is left out, so that one provider cannot stop the others from showing.
    /// </summary>
    public IReadOnlyList<CoordinationLine> GetLines()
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

    public Task HangUp(LineKey key, CancellationToken cancellationToken)
    {
        return GetProvider(key).HangUp(key.Id, cancellationToken);
    }

    /// <summary>
    /// Ends every call that is not idle: connected, incoming, or outgoing. This is the END key. An ATIS being heard is
    /// not a call, so it carries on.
    /// </summary>
    public async Task HangUpAll(CancellationToken cancellationToken)
    {
        foreach (var line in GetLines().Where(l => l.State != LineState.Idle && l.Type != LineType.AtisMonitor))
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

    // On the bus loop
    void OnProviderLinesChanged()
    {
        var lines = GetLines();
        FollowLineCall(lines);
        _bus.Publish(new LinesChanged(lines, GetTabs(lines)));
    }

    // A line call is on while a hotline or coldline is connected
    void FollowLineCall(IReadOnlyList<CoordinationLine> lines)
    {
        var lineCall = lines.Any(l => l.Type is LineType.Hotline or LineType.Coldline && l.State == LineState.Connected);
        if (lineCall == _lineCall) return;
        _lineCall = lineCall;
        if (lineCall) _bus.Publish(new LineCallStarted());
        else _bus.Publish(new LineCallEnded());
    }

    public void Dispose() => _subscription.Dispose();
}
