using Microsoft.Extensions.Logging;
using vatsys;
using VSCSExtension.Core.Coordination;

namespace VSCSExtension.VatSys;

/// <summary>
/// vatSys's own hotlines, coldlines, and monitor lines, through vatSys's public plugin API.
/// vatSys sets up these calls and carries their audio itself.
/// </summary>
sealed class VatSysCoordinationProvider(ILogger<VatSysCoordinationProvider> logger) : ICoordinationProvider, IDisposable
{
    public const string ProviderId = "vatsys";

    readonly object _gate = new();

    // Only changed on vatSys's UI thread. _snapshot is read from any thread, under _gate.
    Dictionary<string, VSCSLine> _linesById = new();
    IReadOnlyList<CoordinationLine> _snapshot = [];
    bool _started;

    public string Id => ProviderId;

    public event EventHandler? LinesChanged;

    /// <summary>
    /// Starts following vatSys's lines. Call on vatSys's UI thread.
    /// </summary>
    public void Start()
    {
        if (_started)
            return;
        
        _started = true;
        Audio.VSCSLinesChanged += OnVatSysLinesChanged;
        
        Refresh();
    }

    public IReadOnlyList<CoordinationLine> GetLines()
    {
        lock (_gate)
        {
            return _snapshot;
        }
    }

    public Task Call(string lineId, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => Audio.Call(GetLine(lineId)));
    }

    public Task Answer(string lineId, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => Audio.Answer(GetLine(lineId)));
    }

    public Task HangUp(string lineId, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => Audio.HangUp(GetLine(lineId)));
    }

    VSCSLine GetLine(string lineId) =>
        _linesById.TryGetValue(lineId, out var line)
            ? line
            : throw new KeyNotFoundException($"vatSys has no line {lineId}");

    void OnVatSysLinesChanged(object? sender, EventArgs e) => Refresh();

    void OnLineStateChanged(object? sender, EventArgs e) => Refresh();

    // Runs on vatSys's UI thread: vatSys raises its events there.
    void Refresh()
    {
        try
        {
            foreach (var line in _linesById.Values)
            {
                line.StateChanged -= OnLineStateChanged;
            }

            var linesById = new Dictionary<string, VSCSLine>(StringComparer.Ordinal);
            var snapshot = new List<CoordinationLine>();
            foreach (var line in Audio.VSCSLines.ToArray())
            {
                if (line is null || line.Type == VSCSLineTypes.None)
                    continue;

                var id = UniqueId(linesById, $"{line.Type}:{line.Name}");
                linesById.Add(id, line);
                line.StateChanged += OnLineStateChanged;
                snapshot.Add(ToLine(id, line));
            }

            _linesById = linesById;
            lock (_gate)
            {
                _snapshot = snapshot;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cannot read the vatSys lines");
            return;
        }

        LinesChanged?.Invoke(this, EventArgs.Empty);
    }

    static string UniqueId(Dictionary<string, VSCSLine> existing, string id)
    {
        var unique = id;
        for (var n = 2; existing.ContainsKey(unique); n++)
        {
            unique = $"{id}#{n}";
        }

        return unique;
    }

    static CoordinationLine ToLine(string id, VSCSLine line)
    {
        var callsign = line.ATC?.Callsign;
        if (string.IsNullOrWhiteSpace(callsign))
        {
            callsign = null;
        }

        // The key shows the line's name, and below it who is at the other end now
        var label = new List<string>();
        if (!string.IsNullOrWhiteSpace(line.Name))
        {
            label.Add(line.Name);
        }
        
        if (callsign is not null && !string.Equals(callsign, line.Name, StringComparison.OrdinalIgnoreCase))
        {
            label.Add(callsign);
        }

        return new CoordinationLine(
            new LineKey(ProviderId, id),
            label,
            callsign,
            ToType(line.Type),
            ToState(line.State),
            Available: callsign is not null || line.External);
    }

    static LineType ToType(VSCSLineTypes type) => type switch
    {
        VSCSLineTypes.Hotline => LineType.Hotline,
        VSCSLineTypes.MonitorIn => LineType.MonitorIn,
        VSCSLineTypes.MonitorOut => LineType.MonitorOut,
        _ => LineType.Coldline,
    };

    static LineState ToState(VSCSLineStates state) => state switch
    {
        VSCSLineStates.Inbound => LineState.Incoming,
        VSCSLineStates.Outbound => LineState.Outgoing,
        VSCSLineStates.Open => LineState.Connected,
        _ => LineState.Idle,
    };

    /// <summary>Stops following vatSys's lines. Call on vatSys's UI thread.</summary>
    public void Stop()
    {
        if (!_started)
            return;
        
        _started = false;

        Audio.VSCSLinesChanged -= OnVatSysLinesChanged;
        foreach (var line in _linesById.Values)
        {
            line.StateChanged -= OnLineStateChanged;
        }
        
        _linesById.Clear();
    }

    // StopAsync normally stops the provider first, on the UI thread
    public void Dispose()
    {
        VatSysThread.Run(Stop);
    }
}
