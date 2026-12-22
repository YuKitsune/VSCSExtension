using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Radio;
using VSCSExtension.Core.Session;

namespace VSCSExtension.Core.Capture;

/// <summary>
/// Tells capture who the controller is, the frequencies they transmit on, and their lines with a call on them, whenever
/// they change.
/// </summary>
/// <remarks>
/// For now it reads the providers. Once they publish their state on the bus (step 7 of docs/ARCHITECTURE-PROPOSAL.md),
/// capture follows that instead, and this goes.
/// </remarks>
public sealed class CaptureContextFeed(
    ICaptureWriter writer,
    IRadioProvider radio,
    ISessionProvider session,
    CoordinationService coordination) : IDisposable
{
    readonly object _sync = new();
    bool _started;

    /// <summary>Tells capture the context now, and each time it changes.</summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        radio.StationsChanged += OnChanged;
        session.SessionChanged += OnChanged;
        coordination.LinesChanged += OnChanged;
        Update();
    }

    void OnChanged(object? sender, EventArgs e) => Update();

    // In order, so that an older context never overtakes a newer one
    void Update()
    {
        lock (_sync) writer.Context(Read());
    }

    CaptureContext Read()
    {
        IReadOnlyList<uint> frequencies;
        string? callsign = null, positionId = null;
        try
        {
            frequencies = radio.GetStations().Where(s => s.Transmit && s.Frequency != 0).Select(s => s.Frequency).Distinct().ToList();
            var controller = session.GetSession();
            callsign = controller.Callsign;
            positionId = controller.PositionId;
        }
        catch
        {
            frequencies = [];
        }

        // The hotlines and coldlines with a call on them, for who a line call was with
        var lines = coordination.GetLines()
            .Where(l => l.Type is LineType.Hotline or LineType.Coldline && l.State != LineState.Idle)
            .Select(l => new CallLine(LineName(l), l.Type.ToString(), l.State == LineState.Connected))
            .ToList();
        return new CaptureContext(callsign, positionId, frequencies, lines);
    }

    // Who is at the other end of a line, as its key names them: the position ID, else the callsign, else the kind of line
    static string LineName(CoordinationLine line) =>
        line.Label.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? line.Callsign ?? line.Type.ToString();

    public void Dispose()
    {
        if (!_started) return;
        radio.StationsChanged -= OnChanged;
        session.SessionChanged -= OnChanged;
        coordination.LinesChanged -= OnChanged;
    }
}
