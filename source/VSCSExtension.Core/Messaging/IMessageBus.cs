namespace VSCSExtension.Core.Messaging;

/// <summary>
/// Tells the services what happened, without them knowing about each other: a publisher sends a message, and every
/// subscriber to its type is handed it.
/// </summary>
/// <remarks>
/// A subscription lasts until it is disposed, so a subscriber disposes its subscriptions when it is disposed itself.
/// Messages are handed to the subscribers on the publisher's thread, one after the other. A subscriber that throws is
/// logged, and the others are still handed the message. Thread-safe.
/// </remarks>
public interface IMessageBus
{
    /// <summary>Hands <paramref name="message"/> to every subscriber to <typeparamref name="T"/>.</summary>
    void Publish<T>(T message) where T : notnull;

    /// <summary>Hands <paramref name="handler"/> each <typeparamref name="T"/> published, until the result is disposed.</summary>
    IDisposable Subscribe<T>(Action<T> handler) where T : notnull;
}
