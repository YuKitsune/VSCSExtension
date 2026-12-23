using VSCSExtension.Core.Coordination.Messages;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Radio.Messages;
using VSCSExtension.Core.Session.Messages;

namespace VSCSExtension.Core.Capture;

/// <summary>
/// Tells capture who the controller is, the frequencies they transmit on, and their lines with a call on them, whenever
/// they change. It follows <see cref="SessionChanged"/>, <see cref="RadioStationsChanged"/> and
/// <see cref="LinesChanged"/>, and writes the context in-band, so the pipeline takes it in order with the audio.
/// </summary>
/// <remarks>The handlers run on the bus loop, one at a time, so each context written is newer than the last.</remarks>
public sealed class CaptureContextFeed : IDisposable
{
    readonly ICaptureWriter _writer;
    readonly IDisposable[] _subscriptions;

    // On the bus loop
    SessionInfo _session = new(false, null);
    IReadOnlyList<RadioStation> _stations = [];
    IReadOnlyList<CoordinationLine> _lines = [];

    public CaptureContextFeed(ICaptureWriter writer, IMessageBus bus)
    {
        _writer = writer;
        _subscriptions =
        [
            bus.Subscribe<SessionChanged>(m => Update(() => _session = m.Session)),
            bus.Subscribe<RadioStationsChanged>(m => Update(() => _stations = m.Stations)),
            bus.Subscribe<LinesChanged>(m => Update(() => _lines = m.Lines)),
        ];
    }

    void Update(Action change)
    {
        change();
        _writer.Context(Context());
    }

    CaptureContext Context()
    {
        var frequencies = _stations.Where(s => s.Transmit && s.Frequency != 0).Select(s => s.Frequency).Distinct().ToList();

        // The hotlines and coldlines with a call on them, for who a line call was with
        var lines = _lines
            .Where(l => l.Type is LineType.Hotline or LineType.Coldline && l.State != LineState.Idle)
            .Select(l => new CallLine(LineName(l), l.Type.ToString(), l.State == LineState.Connected))
            .ToList();
        return new CaptureContext(_session.Callsign, _session.PositionId, frequencies, lines);
    }

    // Who is at the other end of a line, as its label names them: the position ID, else the callsign, else the kind of line
    static string LineName(CoordinationLine line) =>
        line.Label.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? line.Callsign ?? line.Type.ToString();

    public void Dispose()
    {
        foreach (var subscription in _subscriptions)
        {
            subscription.Dispose();
        }
    }
}
