using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Tests;

/// <summary>
/// An <see cref="IMessageBus"/> for tests: <see cref="Publish{T}"/> hands the message on before it returns, so a test
/// needs no waiting.
/// </summary>
/// <remarks>
/// <para>Like <see cref="MessageBus"/>, it hands messages on one at a time, in the order they were published: a message
/// published by a subscriber is handed on once the message being handed on is done with, never in the middle of it.</para>
/// <para>Unlike <see cref="MessageBus"/>, a subscriber that throws fails the test: <see cref="Publish{T}"/> throws, once
/// every message is handed on.</para>
/// </remarks>
sealed class ImmediateMessageBus : IMessageBus
{
    readonly object _sync = new();
    readonly Queue<Action<List<Exception>>> _deliveries = new();
    readonly Dictionary<Type, List<Subscription>> _subscriptions = new();
    bool _delivering;

    public void Publish<T>(T message) where T : notnull
    {
        lock (_sync)
        {
            _deliveries.Enqueue(failures => Hand(message, failures));
            // A subscriber is publishing: the message is handed on after the one being handed on now
            if (_delivering)
            {
                return;
            }

            _delivering = true;
        }

        var failures = new List<Exception>();
        while (true)
        {
            Action<List<Exception>> delivery;
            lock (_sync)
            {
                if (_deliveries.Count == 0)
                {
                    _delivering = false;
                    break;
                }

                delivery = _deliveries.Dequeue();
            }

            delivery(failures);
        }

        if (failures.Count == 1)
        {
            throw failures[0];
        }

        if (failures.Count > 1)
        {
            throw new AggregateException(failures);
        }
    }

    public IDisposable Subscribe<T>(Action<T> handler) where T : notnull
    {
        var subscription = new Subscription(handler, this, typeof(T));
        lock (_sync)
        {
            if (!_subscriptions.TryGetValue(typeof(T), out var list))
            {
                _subscriptions[typeof(T)] = list = [];
            }

            list.Add(subscription);
        }

        return subscription;
    }

    void Hand<T>(T message, List<Exception> failures) where T : notnull
    {
        Subscription[] subscriptions;
        lock (_sync)
        {
            if (!_subscriptions.TryGetValue(typeof(T), out var list))
            {
                return;
            }

            subscriptions = [.. list];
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
                failures.Add(ex);
            }
        }
    }

    sealed class Subscription(Delegate handler, ImmediateMessageBus bus, Type type) : IDisposable
    {
        public Delegate Handler { get; } = handler;

        public bool Disposed { get; private set; }

        public void Dispose()
        {
            lock (bus._sync)
            {
                Disposed = true;
                if (bus._subscriptions.TryGetValue(type, out var list))
                {
                    list.Remove(this);
                }
            }
        }
    }
}
