using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Coordination;

namespace VSCSExtension.Tests;

public class CallHistoryTests
{
    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
    readonly CallHistory _history;

    public CallHistoryTests()
    {
        _history = new CallHistory(_time);
    }

    static CoordinationLine Line(string id, LineState state) =>
        new(new LineKey("test", id), [id], id + "_CTR", LineType.Coldline, state, true);

    [Fact]
    public void AnAnsweredIncomingCall_IsRecorded()
    {
        _history.Update([Line("SDY", LineState.Idle)]);
        _history.Update([Line("SDY", LineState.Incoming)]);
        _history.Update([Line("SDY", LineState.Connected)]);
        _history.Update([Line("SDY", LineState.Idle)]);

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
        _history.Update([Line("BYP", LineState.Outgoing)]);
        _history.Update([Line("BYP", LineState.Idle)]);

        var call = _history.GetCalls().ShouldHaveSingleItem();
        call.Direction.ShouldBe(CallDirection.Outgoing);
        call.Answered.ShouldBeFalse();
        call.Ended.ShouldBeTrue();
    }

    [Fact]
    public void ALineThatConnectsAtOnce_IsOutgoingOnlyIfDialled()
    {
        _history.NoteDialled(new LineKey("test", "HOT"));
        _history.Update([Line("HOT", LineState.Connected), Line("OTHER", LineState.Connected)]);

        var calls = _history.GetCalls();
        calls.Single(c => c.Name == "HOT").Direction.ShouldBe(CallDirection.Outgoing);
        calls.Single(c => c.Name == "OTHER").Direction.ShouldBe(CallDirection.Incoming);
    }

    [Fact]
    public void Calls_AreNewestFirst_AndClearForgetsThem()
    {
        var changes = 0;
        _history.Changed += (_, _) => changes++;

        _history.Update([Line("A", LineState.Incoming)]);
        _time.Advance(TimeSpan.FromMinutes(1));
        _history.Update([Line("A", LineState.Idle), Line("B", LineState.Outgoing)]);

        _history.GetCalls().Select(c => c.Name).ShouldBe(["B", "A"]);
        changes.ShouldBe(2);

        _history.Clear();
        _history.GetCalls().ShouldBeEmpty();
    }

    [Fact]
    public void ListeningToAnAtis_IsNotACall()
    {
        static CoordinationLine Atis(LineState state) =>
            new(new LineKey("atis", "YSSY_ATIS"), ["YSSY"], "YSSY_ATIS", LineType.AtisMonitor, state, true, Facility.Atis);

        _history.NoteDialled(new LineKey("atis", "YSSY_ATIS"));
        _history.Update([Atis(LineState.Idle)]);
        _history.Update([Atis(LineState.Connected)]);
        _history.Update([Atis(LineState.Idle)]);
        _history.Update([]);

        _history.GetCalls().ShouldBeEmpty();
    }
}
