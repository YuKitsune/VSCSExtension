namespace VSCSExtension.Core.Messaging;

/// <summary>
/// Tells the services what happened, without them knowing about each other: a publisher sends a message, and every
/// subscriber to its type is handed it.
/// </summary>
/// <remarks>
/// <para>A subscription lasts until it is disposed, so a subscriber disposes its subscriptions when it is disposed itself.
/// Once disposed, it is handed nothing more.</para>
/// <para>Publishing never waits for the subscribers: messages are handed to them later, on the bus's own thread, one at a
/// time, in the order they were published. So a publisher on an audio thread never runs a subscriber's code, and a
/// subscriber never runs at the same time as another. A subscriber that throws is logged, and the others are still
/// handed the message. Thread-safe.</para>
/// </remarks>
public interface IMessageBus
{
    /// <summary>Hands <paramref name="message"/> to every subscriber to <typeparamref name="T"/>, soon. Never waits.</summary>
    void Publish<T>(T message) where T : notnull;

    /// <summary>Hands <paramref name="handler"/> each <typeparamref name="T"/> published, until the result is disposed.</summary>
    IDisposable Subscribe<T>(Action<T> handler) where T : notnull;
}
