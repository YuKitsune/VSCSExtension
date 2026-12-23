using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Tests;

public sealed class MessageBusTests : IDisposable
{
    readonly MessageBus _bus = new(NullLogger<MessageBus>.Instance);

    public void Dispose() => _bus.Dispose();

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
        _bus.Settle();

        first.ShouldBe([1]);
        second.ShouldBe([1]);
        pongs.ShouldBe(0);
    }

    [Fact]
    public void Publish_NeverRunsASubscriber_OnThePublishersThread()
    {
        using var handed = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var publisher = Environment.CurrentManagedThreadId;
        var subscriber = 0;
        using var a = _bus.Subscribe<Ping>(_ =>
        {
            subscriber = Environment.CurrentManagedThreadId;
            handed.Set();
            release.Wait();
        });

        // Returns while the subscriber is still busy
        _bus.Publish(new Ping(1));
        handed.Wait(TimeSpan.FromSeconds(5)).ShouldBeTrue();
        release.Set();

        subscriber.ShouldNotBe(publisher);
    }

    [Fact]
    public void Messages_AreHandedOn_OneAtATime_InTheOrderPublished()
    {
        var heard = new List<int>();
        var busy = 0;
        var overlapped = false;
        using var a = _bus.Subscribe<Ping>(p =>
        {
            if (Interlocked.Increment(ref busy) > 1)
            {
                overlapped = true;
            }

            heard.Add(p.Number);
            Interlocked.Decrement(ref busy);
        });

        for (var i = 0; i < 100; i++)
        {
            _bus.Publish(new Ping(i));
        }

        _bus.Settle();

        heard.ShouldBe(Enumerable.Range(0, 100));
        overlapped.ShouldBeFalse();
    }

    [Fact]
    public void ADisposedSubscription_IsHandedNothingMore()
    {
        var heard = new List<int>();
        var subscription = _bus.Subscribe<Ping>(p => heard.Add(p.Number));

        _bus.Publish(new Ping(1));
        _bus.Settle();
        subscription.Dispose();
        subscription.Dispose();
        _bus.Publish(new Ping(2));
        _bus.Settle();

        heard.ShouldBe([1]);
    }

    [Fact]
    public void ASubscriptionDisposed_BeforeAMessageIsHandedOn_IsNotHandedIt()
    {
        using var handed = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var blocker = _bus.Subscribe<Pong>(_ =>
        {
            handed.Set();
            release.Wait();
        });
        var heard = 0;
        var subscription = _bus.Subscribe<Ping>(_ => heard++);

        _bus.Publish(new Pong());
        handed.Wait(TimeSpan.FromSeconds(5)).ShouldBeTrue();
        _bus.Publish(new Ping(1));
        subscription.Dispose();
        release.Set();
        _bus.Settle();

        heard.ShouldBe(0);
    }

    [Fact]
    public void ASubscriberThatThrows_DoesNotStopTheOthers()
    {
        var heard = new List<int>();
        using var a = _bus.Subscribe<Ping>(_ => throw new InvalidOperationException());
        using var b = _bus.Subscribe<Ping>(p => heard.Add(p.Number));

        Should.NotThrow(() => _bus.Publish(new Ping(1)));
        _bus.Settle();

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
        _bus.Settle();

        heard.ShouldBe(1);
    }
}
