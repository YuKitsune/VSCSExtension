using Shouldly;

namespace VSCSExtension.Tests;

public sealed class ImmediateMessageBusTests
{
    readonly ImmediateMessageBus _bus = new();

    sealed record Ping(int Number);

    sealed record Pong(int Number);

    [Fact]
    public void Publish_HandsTheMessageOn_BeforeItReturns()
    {
        var heard = new List<int>();
        using var a = _bus.Subscribe<Ping>(p => heard.Add(p.Number));

        _bus.Publish(new Ping(1));

        heard.ShouldBe([1]);
    }

    [Fact]
    public void AMessagePublishedByASubscriber_IsHandedOn_AfterTheOneBeingHandedOn()
    {
        var heard = new List<string>();
        using var a = _bus.Subscribe<Ping>(p =>
        {
            _bus.Publish(new Pong(p.Number));
            heard.Add($"ping {p.Number} (first)");
        });
        using var b = _bus.Subscribe<Ping>(p => heard.Add($"ping {p.Number} (second)"));
        using var c = _bus.Subscribe<Pong>(p => heard.Add($"pong {p.Number}"));

        _bus.Publish(new Ping(1));

        heard.ShouldBe(["ping 1 (first)", "ping 1 (second)", "pong 1"]);
    }

    [Fact]
    public void ADisposedSubscription_IsHandedNothingMore()
    {
        var heard = new List<int>();
        var subscription = _bus.Subscribe<Ping>(p => heard.Add(p.Number));

        _bus.Publish(new Ping(1));
        subscription.Dispose();
        _bus.Publish(new Ping(2));

        heard.ShouldBe([1]);
    }

    [Fact]
    public void ASubscriberThatThrows_FailsThePublish_AfterTheOthersAreHandedTheMessage()
    {
        var heard = new List<int>();
        using var a = _bus.Subscribe<Ping>(_ => throw new InvalidOperationException("broken"));
        using var b = _bus.Subscribe<Ping>(p => heard.Add(p.Number));

        Should.Throw<InvalidOperationException>(() => _bus.Publish(new Ping(1)));

        heard.ShouldBe([1]);
    }
}
