using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Coordination.Messages;

namespace VSCSExtension.Tests;

/// <summary>
/// The calls CoordinationService rejects before the controller sees them, the call queue it keeps, and the lines it
/// shows as busy because the other end rejected the call.
/// </summary>
public class CallScreeningTests : IDisposable
{
    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero));
    readonly ImmediateMessageBus _bus = new();
    readonly FakeCoordinationProvider _vatSys;
    readonly List<LinesChanged> _published = [];
    readonly CoordinationService _service;
    readonly IDisposable _subscription;

    public CallScreeningTests()
    {
        _vatSys = new FakeCoordinationProvider("vatsys") { Bus = _bus };
        _vatSys.AddLine("SDY", type: LineType.Hotline);
        _vatSys.AddLine("BIK", type: LineType.Hotline);
        foreach (var id in new[] { "C1", "C2", "C3", "C4", "C5", "C6" })
        {
            _vatSys.AddLine(id);
        }

        _service = new CoordinationService([_vatSys], _bus, _time);
        _subscription = _bus.Subscribe<LinesChanged>(_published.Add);
    }

    public void Dispose()
    {
        _subscription.Dispose();
        _service.Dispose();
    }

    LineState Shown(string id) => _published[^1].Lines.Single(l => l.Key.Id == id).State;

    bool Busy(string id) => _published[^1].Lines.Single(l => l.Key.Id == id).Busy;

    int? Place(string id) => _published[^1].Lines.Single(l => l.Key.Id == id).QueuePosition;

    [Fact]
    public void AColdline_RingingWhileOnALineCall_JoinsTheQueue()
    {
        _vatSys.SetState("C1", LineState.Connected);

        _vatSys.SetState("C2", LineState.Incoming);

        Shown("C2").ShouldBe(LineState.Incoming);
        _vatSys.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void TheQueue_HasNoLimit()
    {
        foreach (var id in new[] { "C1", "C2", "C3", "C4", "C5", "C6" })
        {
            _vatSys.SetState(id, LineState.Incoming);
        }

        Shown("C6").ShouldBe(LineState.Incoming);
        Place("C6").ShouldBe(5);
        _vatSys.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void TheQueue_IsInTheOrderTheCallsRangIn_NotTheOrderOfTheLines()
    {
        _vatSys.SetState("C3", LineState.Incoming);
        _vatSys.SetState("C1", LineState.Incoming);
        _vatSys.SetState("C2", LineState.Incoming);

        Place("C3").ShouldBe(0);
        Place("C1").ShouldBe(1);
        Place("C2").ShouldBe(2);
        _service.GetLines().Single(l => l.Key.Id == "C3").QueuePosition.ShouldBe(0);
    }

    [Fact]
    public void AnsweringACall_MovesTheCallsAfterItUp_AndTakesItOutOfTheQueue()
    {
        _vatSys.SetState("C3", LineState.Incoming);
        _vatSys.SetState("C1", LineState.Incoming);
        _vatSys.SetState("C2", LineState.Incoming);

        _vatSys.SetState("C1", LineState.Connected);

        Place("C1").ShouldBeNull();
        Place("C3").ShouldBe(0);
        Place("C2").ShouldBe(1);

        _vatSys.SetState("C4", LineState.Incoming);

        Place("C4").ShouldBe(2);
    }

    [Fact]
    public void ACallThatRingsInAgain_GoesToTheEndOfTheQueue()
    {
        _vatSys.SetState("C1", LineState.Incoming);
        _vatSys.SetState("C2", LineState.Incoming);

        _vatSys.SetState("C1", LineState.Idle);
        _vatSys.SetState("C1", LineState.Incoming);

        Place("C2").ShouldBe(0);
        Place("C1").ShouldBe(1);
    }

    [Fact]
    public void AHotline_WhileTheLineIsFree_OpensAsItDoes()
    {
        _vatSys.SetState("C1", LineState.Incoming);

        _vatSys.SetState("SDY", LineState.Connected);

        Shown("SDY").ShouldBe(LineState.Connected);
        _vatSys.Calls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("C1")]
    [InlineData("BIK")]
    public void AHotline_WhileOnALineCall_IsRejected_AndNeverShows(string connected)
    {
        _vatSys.SetState(connected, LineState.Connected);
        var lineCalls = new List<object>();
        using var started = _bus.Subscribe<LineCallStarted>(lineCalls.Add);
        using var ended = _bus.Subscribe<LineCallEnded>(lineCalls.Add);

        _vatSys.SetState("SDY", LineState.Connected);

        Shown("SDY").ShouldBe(LineState.Idle);
        _vatSys.Calls.ShouldBe(["hangup SDY"]);

        _vatSys.SetState("SDY", LineState.Idle);

        Shown("SDY").ShouldBe(LineState.Idle);
        Busy("SDY").ShouldBeFalse();
        lineCalls.ShouldBeEmpty();
    }

    [Fact]
    public void AHotlineThisControllerCalls_WhileOnALineCall_IsNotRejected()
    {
        _vatSys.SetState("C1", LineState.Connected);

        _vatSys.SetState("SDY", LineState.Outgoing);
        _vatSys.SetState("SDY", LineState.Connected);

        Shown("SDY").ShouldBe(LineState.Connected);
        _vatSys.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void ACallThereAlready_IsNotRejected()
    {
        var bus = new ImmediateMessageBus();
        var vatSys = new FakeCoordinationProvider("vatsys") { Bus = bus };
        vatSys.AddLine("C1", LineState.Connected);
        vatSys.AddLine("SDY", LineState.Connected, LineType.Hotline);
        using var service = new CoordinationService([vatSys], bus, _time);

        vatSys.RaiseLinesChanged();

        vatSys.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void AnOutgoingCall_EndedByTheOtherEndAtOnce_ShowsBusy_ForFiveSeconds()
    {
        _vatSys.SetState("C1", LineState.Outgoing);
        _time.Advance(TimeSpan.FromMilliseconds(200));
        _vatSys.SetState("C1", LineState.Idle);

        Shown("C1").ShouldBe(LineState.Idle);
        Busy("C1").ShouldBeTrue();
        _service.GetLines().Single(l => l.Key.Id == "C1").Busy.ShouldBeTrue();

        _time.Advance(TimeSpan.FromSeconds(4.9));
        Busy("C1").ShouldBeTrue();

        _time.Advance(TimeSpan.FromSeconds(0.1));
        Busy("C1").ShouldBeFalse();
    }

    [Fact]
    public void AHotlineCall_OpenedAndClosedByTheOtherEndAtOnce_ShowsBusy()
    {
        _vatSys.SetState("SDY", LineState.Outgoing);
        _vatSys.SetState("SDY", LineState.Connected);
        _time.Advance(TimeSpan.FromMilliseconds(100));
        _vatSys.SetState("SDY", LineState.Idle);

        Busy("SDY").ShouldBeTrue();
    }

    [Fact]
    public void AnOutgoingCall_EndingAfterAQuarterSecond_IsNotBusy()
    {
        _vatSys.SetState("C1", LineState.Outgoing);
        _time.Advance(TimeSpan.FromMilliseconds(250));
        _vatSys.SetState("C1", LineState.Idle);

        Busy("C1").ShouldBeFalse();
    }

    [Fact]
    public async Task AnOutgoingCall_ThisControllerHangsUpAtOnce_IsNotBusy()
    {
        _vatSys.SetState("C1", LineState.Outgoing);
        await _service.HangUp(new LineKey("vatsys", "C1"), CancellationToken.None);
        _vatSys.SetState("C1", LineState.Idle);

        Busy("C1").ShouldBeFalse();
    }

    [Fact]
    public void ABusyLine_CalledAgain_IsNoLongerBusy()
    {
        _vatSys.SetState("C1", LineState.Outgoing);
        _vatSys.SetState("C1", LineState.Idle);

        _vatSys.SetState("C1", LineState.Outgoing);

        Busy("C1").ShouldBeFalse();
    }
}
