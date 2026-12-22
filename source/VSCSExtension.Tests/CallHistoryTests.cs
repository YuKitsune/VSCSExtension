using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Coordination.Messages;

namespace VSCSExtension.Tests;

public class CallHistoryTests
{
    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
    readonly ImmediateMessageBus _bus = new();
    readonly CallHistory _history;
    readonly List<CallHistoryChanged> _published = [];

    public CallHistoryTests()
    {
        _history = new CallHistory(_time, _bus);
        _bus.Subscribe<CallHistoryChanged>(_published.Add);
    }

    // The lines as Coordination publishes them
    void Lines(IReadOnlyList<CoordinationLine> lines) => _bus.Publish(new LinesChanged(lines, []));

    static CoordinationLine Line(string id, LineState state) =>
        new(new LineKey("test", id), [id], id + "_CTR", LineType.Coldline, state, true);

    [Fact]
    public void AnAnsweredIncomingCall_IsRecorded()
    {
        Lines([Line("SDY", LineState.Idle)]);
        Lines([Line("SDY", LineState.Incoming)]);
        Lines([Line("SDY", LineState.Connected)]);
        Lines([Line("SDY", LineState.Idle)]);

        var call = _history.GetCalls().ShouldHaveSingleItem();
        call.Name.ShouldBe("SDY");
        call.Callsign.ShouldBe("SDY_CTR");
        call.Direction.ShouldBe(CallDirection.Incoming);
        call.Time.ShouldBe(_time.GetUtcNow());
        call.Answered.ShouldBeTrue();
        call.Ended.ShouldBeTrue();
    }

    [Fact]
    public void AnOutgoingCallNobodyAnswers_IsUnanswered()
    {
        Lines([Line("BYP", LineState.Outgoing)]);
        Lines([Line("BYP", LineState.Idle)]);

        var call = _history.GetCalls().ShouldHaveSingleItem();
        call.Direction.ShouldBe(CallDirection.Outgoing);
        call.Answered.ShouldBeFalse();
        call.Ended.ShouldBeTrue();
    }

    [Fact]
    public void ALineThatConnectsAtOnce_IsOutgoingOnlyIfDialled()
    {
        _bus.Publish(new LineDialled(new LineKey("test", "HOT")));
        Lines([Line("HOT", LineState.Connected), Line("OTHER", LineState.Connected)]);

        var calls = _history.GetCalls();
        calls.Single(c => c.Name == "HOT").Direction.ShouldBe(CallDirection.Outgoing);
        calls.Single(c => c.Name == "OTHER").Direction.ShouldBe(CallDirection.Incoming);
    }

    [Fact]
    public void Calls_AreNewestFirst_AndClearForgetsThem()
    {
        Lines([Line("A", LineState.Incoming)]);
        _time.Advance(TimeSpan.FromMinutes(1));
        Lines([Line("A", LineState.Idle), Line("B", LineState.Outgoing)]);

        _history.GetCalls().Select(c => c.Name).ShouldBe(["B", "A"]);
        _published.Count.ShouldBe(2);
        _published[^1].Calls.ShouldBe(_history.GetCalls());

        _history.Clear();
        _history.GetCalls().ShouldBeEmpty();
        _published[^1].Calls.ShouldBeEmpty();
    }

    [Fact]
    public void ListeningToAnAtis_IsNotACall()
    {
        static CoordinationLine Atis(LineState state) =>
            new(new LineKey("atis", "YSSY_ATIS"), ["YSSY"], "YSSY_ATIS", LineType.AtisMonitor, state, true, Facility.Atis);

        _bus.Publish(new LineDialled(new LineKey("atis", "YSSY_ATIS")));
        Lines([Atis(LineState.Idle)]);
        Lines([Atis(LineState.Connected)]);
        Lines([Atis(LineState.Idle)]);
        Lines([]);

        _history.GetCalls().ShouldBeEmpty();
        _published.ShouldBeEmpty();
    }
}
