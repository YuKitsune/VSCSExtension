using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Tests;

public class MessageBusTests
{
    readonly MessageBus _bus = new(NullLogger<MessageBus>.Instance);

    sealed record Ping(int Number);

    sealed record Pong;

    [Fact]
    public void Publish_HandsTheMessage_ToEachSubscriberToItsType()
    {
        var first = new List<int>();
        var second = new List<int>();
        var pongs = 0;
        using var a = _bus.Subscribe<Ping>(p => first.Add(p.Number));
        using var b = _bus.Subscribe<Ping>(p => second.Add(p.Number));
        using var c = _bus.Subscribe<Pong>(_ => pongs++);

        _bus.Publish(new Ping(1));

        first.ShouldBe([1]);
        second.ShouldBe([1]);
        pongs.ShouldBe(0);
    }

    [Fact]
    public void ADisposedSubscription_IsHandedNothingMore()
    {
        var heard = new List<int>();
        var subscription = _bus.Subscribe<Ping>(p => heard.Add(p.Number));

        _bus.Publish(new Ping(1));
        subscription.Dispose();
        subscription.Dispose();
        _bus.Publish(new Ping(2));

        heard.ShouldBe([1]);
    }

    [Fact]
    public void ASubscriberThatThrows_DoesNotStopTheOthers()
    {
        var heard = new List<int>();
        using var a = _bus.Subscribe<Ping>(_ => throw new InvalidOperationException());
        using var b = _bus.Subscribe<Ping>(p => heard.Add(p.Number));

        Should.NotThrow(() => _bus.Publish(new Ping(1)));

        heard.ShouldBe([1]);
    }

    [Fact]
    public void ASubscriber_CanUnsubscribe_WhileBeingHandedAMessage()
    {
        var heard = 0;
        IDisposable? subscription = null;
        subscription = _bus.Subscribe<Ping>(_ =>
        {
            heard++;
            subscription!.Dispose();
        });

        _bus.Publish(new Ping(1));
        _bus.Publish(new Ping(2));

        heard.ShouldBe(1);
    }
}
