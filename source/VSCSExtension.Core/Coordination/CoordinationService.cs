using VSCSExtension.Core.Coordination.Messages;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Core.Coordination;

/// <summary>
/// Puts the lines of all the <see cref="ICoordinationProvider"/>s together, and sends each command to the provider
/// that owns the line. The UI only talks to this service, so providers can be added or replaced without changing it.
/// Follows the providers' <see cref="ProviderLinesChanged"/>, and publishes <see cref="LinesChanged"/>,
/// <see cref="LineDialled"/>, <see cref="LineCallStarted"/> and <see cref="LineCallEnded"/>. Keeps the
/// <see cref="CoordinationSettings"/>, and publishes <see cref="CoordinationSettingsChanged"/> when they change.
/// </summary>
public sealed class CoordinationService : IDisposable
{
    readonly Dictionary<string, ICoordinationProvider> _providers;
    readonly IMessageBus _bus;
    bool _lineCall; // on the bus loop: LineCallStarted was published, and LineCallEnded not yet
    readonly IDisposable _subscription;
    readonly ISettingsProvider<CoordinationSettings>? _store;
    readonly object _sync = new();
    CoordinationSettings _settings;

    /// <param name="providers">The providers of the lines.</param>
    /// <param name="bus">Where the providers' lines changing come from, and the lines and line calls are published.</param>
    /// <param name="store">Where the settings are kept. Without it, they are the defaults, and not kept.</param>
    public CoordinationService(
        IEnumerable<ICoordinationProvider> providers,
        IMessageBus bus,
        ISettingsProvider<CoordinationSettings>? store = null)
    {
        _bus = bus;
        _store = store;
        _settings = store?.Load().Clone() ?? new CoordinationSettings();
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
            if (_providers.ContainsKey(m.ProviderId))
            {
                OnProviderLinesChanged();
            }
        });
    }

    /// <summary>
    /// The lines of all the providers, in the order the providers were registered.
    /// A provider that fails is left out, so that one provider cannot stop the others from being reported.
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

    /// <summary>The settings now.</summary>
    public CoordinationSettings GetSettings()
    {
        lock (_sync)
        {
            return _settings.Clone();
        }
    }

    /// <summary>Applies and saves the settings, and publishes them. Returns them as applied.</summary>
    public CoordinationSettings UpdateSettings(CoordinationSettings settings)
    {
        var applied = settings.Clone();
        lock (_sync)
        {
            _settings = applied;
            // Under the lock, so the settings are published in the order they changed
            _bus.Publish(new CoordinationSettingsChanged(applied.Clone()));
        }

        _store?.Save(applied.Clone());
        return applied.Clone();
    }

    /// <summary>Calls the other end of an idle line. The call counts as outgoing (<see cref="LineDialled"/>).</summary>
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
    /// Ends the calls going on: connected or outgoing. The calls in the queue keep ringing, to be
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

    // On the bus loop
    void OnProviderLinesChanged()
    {
        var lines = GetLines();
        FollowLineCall(lines);
        _bus.Publish(new LinesChanged(lines));
    }

    // A line call is on while a hotline or coldline is connected
    void FollowLineCall(IReadOnlyList<CoordinationLine> lines)
    {
        var lineCall = lines.Any(l => l.Type is LineType.Hotline or LineType.Coldline && l.State == LineState.Connected);
        if (lineCall == _lineCall)
        {
            return;
        }

        _lineCall = lineCall;
        if (lineCall)
        {
            _bus.Publish(new LineCallStarted());
        }
        else
        {
            _bus.Publish(new LineCallEnded());
        }
    }

    public void Dispose() => _subscription.Dispose();
}
