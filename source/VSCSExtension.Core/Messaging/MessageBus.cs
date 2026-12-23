using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace VSCSExtension.Core.Messaging;

/// <summary>The services' <see cref="IMessageBus"/>, in memory.</summary>
/// <remarks>
/// Messages wait in a channel, and one loop hands them to the subscribers. A publisher only adds to the channel, so one
/// on an audio thread never waits on anything slow.
/// </remarks>
public sealed class MessageBus : IMessageBus, IDisposable
{
    readonly ILogger _logger;
    readonly object _sync = new();
    readonly Channel<Action> _deliveries = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions
    {
        SingleReader = true,
        // The loop carries on on the thread pool, never on the publisher's thread
        AllowSynchronousContinuations = false,
    });
    readonly Task _loop;

    // Each message type's subscriptions. Replaced, never changed, so that delivering needs no lock.
    readonly Dictionary<Type, Subscription[]> _subscriptions = new();

    public MessageBus(ILogger<MessageBus> logger)
    {
        _logger = logger;
        _loop = Task.Run(Deliver);
    }

    public void Publish<T>(T message) where T : notnull
    {
        lock (_sync)
        {
            if (!_subscriptions.ContainsKey(typeof(T)))
            {
                return;
            }
        }

        _deliveries.Writer.TryWrite(() => Hand(message));
    }

    public IDisposable Subscribe<T>(Action<T> handler) where T : notnull
    {
        var subscription = new Subscription(handler, this, typeof(T));
        lock (_sync)
        {
            _subscriptions[typeof(T)] = [.. SubscriptionsTo(typeof(T)), subscription];
        }

        return subscription;
    }

    /// <summary>Stops handing messages on, after those being handed now.</summary>
    public void Dispose()
    {
        _deliveries.Writer.TryComplete();
        _loop.Wait(TimeSpan.FromSeconds(1));
    }

    async Task Deliver()
    {
        var reader = _deliveries.Reader;
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            while (reader.TryRead(out var delivery))
            {
                delivery();
            }
        }
    }

    // On the loop
    void Hand<T>(T message) where T : notnull
    {
        Subscription[]? subscriptions;
        lock (_sync)
        {
            _subscriptions.TryGetValue(typeof(T), out subscriptions);
        }

        if (subscriptions is null)
        {
            return;
        }

        foreach (var subscription in subscriptions)
        {
            if (subscription.Disposed)
            {
                continue;
            }

            try
            {
                ((Action<T>)subscription.Handler)(message);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("{Message} handler failed: {Error}", typeof(T).Name, ex.GetType().Name);
            }
        }
    }

    void Unsubscribe(Subscription subscription)
    {
        lock (_sync)
        {
            var left = SubscriptionsTo(subscription.Type).Where(s => !ReferenceEquals(s, subscription)).ToArray();
            if (left.Length == 0)
            {
                _subscriptions.Remove(subscription.Type);
            }
            else
            {
                _subscriptions[subscription.Type] = left;
            }
        }
    }

    // Call under _sync
    Subscription[] SubscriptionsTo(Type type) => _subscriptions.TryGetValue(type, out var subscriptions) ? subscriptions : [];

    sealed class Subscription(Delegate handler, MessageBus bus, Type type) : IDisposable
    {
        int _disposed;

        public Delegate Handler { get; } = handler;

        public Type Type { get; } = type;

        public bool Disposed => Interlocked.CompareExchange(ref _disposed, 0, 0) == 1;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                bus.Unsubscribe(this);
            }
        }
    }
}
