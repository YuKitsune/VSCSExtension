using NSubstitute;
using Shouldly;
using VSCSExtension.Core.Capture;
using VSCSExtension.Core.Coordination.Messages;
using VSCSExtension.Core.Radio.Messages;
using VSCSExtension.Core.Session.Messages;

namespace VSCSExtension.Tests;

/// <summary>Capture's context: who the controller is, their frequencies and their lines, from what the modules publish.</summary>
public sealed class CaptureContextFeedTests : IDisposable
{
    readonly ImmediateMessageBus _bus = new();
    readonly ICaptureWriter _writer = Substitute.For<ICaptureWriter>();
    readonly CaptureContextFeed _feed;

    public CaptureContextFeedTests()
    {
        _feed = new CaptureContextFeed(_writer, _bus);
    }

    public void Dispose() => _feed.Dispose();

    CaptureContext Last => (CaptureContext)_writer.ReceivedCalls().Last().GetArguments()[0]!;

    static RadioStation Station(string id, uint frequency, bool transmit) =>
        new(id, id, frequency, Receive: true, transmit, Receiving: false, []);

    static CoordinationLine Line(string label, LineType type, LineState state) =>
        new(new LineKey("vatsys", label), [label], label + "_CTR", type, state, true);

    [Fact]
    public void EachChange_WritesTheWholeContext_InBand()
    {
        _bus.Publish(new SessionChanged(new SessionInfo(true, "ML-BIK_CTR", CanTransmit: true, PositionId: "BIK")));
        _bus.Publish(new RadioStationsChanged([
            Station("a", 118_500_000, transmit: true),
            Station("b", 118_500_000, transmit: true),
            Station("c", 124_200_000, transmit: false),
        ]));
        _bus.Publish(new LinesChanged([
            Line("SDY", LineType.Hotline, LineState.Connected),
            Line("BYP", LineType.Coldline, LineState.Incoming),
            Line("ELW", LineType.Coldline, LineState.Idle),
            Line("MON", LineType.MonitorIn, LineState.Connected),
        ], []));

        _writer.ReceivedCalls().Count().ShouldBe(3);
        Last.Callsign.ShouldBe("ML-BIK_CTR");
        Last.PositionId.ShouldBe("BIK");
        Last.TransmitFrequencies.ShouldBe([118_500_000u]);
        Last.Lines.ShouldBe([new CallLine("SDY", "Hotline", IsOpen: true), new CallLine("BYP", "Coldline", IsOpen: false)]);
    }

    [Fact]
    public void Disconnecting_ForgetsWhoTheControllerWas()
    {
        _bus.Publish(new SessionChanged(new SessionInfo(true, "ML-BIK_CTR", PositionId: "BIK")));
        _bus.Publish(new SessionChanged(new SessionInfo(false, null)));

        Last.Callsign.ShouldBeNull();
        Last.PositionId.ShouldBeNull();
    }
}
