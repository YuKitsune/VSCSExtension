using Microsoft.Extensions.Logging;

namespace VSCSExtension.Core.Messaging;

/// <summary>The services' <see cref="IMessageBus"/>, in memory.</summary>
public sealed class MessageBus(ILogger<MessageBus> logger) : IMessageBus
{
    readonly object _sync = new();

    // Each message type's handlers. Replaced, never changed, so that publishing needs no lock.
    readonly Dictionary<Type, Delegate[]> _handlers = new();

    public void Publish<T>(T message) where T : notnull
    {
        Delegate[]? handlers;
        lock (_sync) _handlers.TryGetValue(typeof(T), out handlers);
        if (handlers is null) return;

        foreach (var handler in handlers)
        {
            try
            {
                ((Action<T>)handler)(message);
            }
            catch (Exception ex)
            {
                logger.LogWarning("{Message} handler failed: {Error}", typeof(T).Name, ex.GetType().Name);
            }
        }
    }

    public IDisposable Subscribe<T>(Action<T> handler) where T : notnull
    {
        lock (_sync)
        {
            _handlers[typeof(T)] = [.. Handlers(typeof(T)), handler];
        }

        return new Subscription(() =>
        {
            lock (_sync)
            {
                var left = Handlers(typeof(T)).Where(h => !ReferenceEquals(h, handler)).ToArray();
                if (left.Length == 0) _handlers.Remove(typeof(T));
                else _handlers[typeof(T)] = left;
            }
        });
    }

    // Call under _sync
    Delegate[] Handlers(Type type) => _handlers.TryGetValue(type, out var handlers) ? handlers : [];

    sealed class Subscription(Action unsubscribe) : IDisposable
    {
        int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) unsubscribe();
        }
    }
}
