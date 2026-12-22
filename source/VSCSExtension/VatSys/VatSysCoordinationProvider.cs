using System.Reflection;
using Microsoft.Extensions.Logging;
using vatsys;
using VSCSExtension.Core;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Coordination.Messages;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.VatSys;

/// <summary>
/// vatSys's own hotlines, coldlines, and monitor lines, through vatSys's public plugin API.
/// vatSys sets up these calls and carries their audio itself. Publishes <see cref="ProviderLinesChanged"/>.
/// </summary>
sealed class VatSysCoordinationProvider(IMessageBus bus, ILogger<VatSysCoordinationProvider> logger) 
    : ICoordinationProvider, IStartable, IDisposable
{
    public const string ProviderId = "vatsys";

    readonly object _gate = new();

    // Only changed on vatSys's UI thread. _snapshot is read from any thread, under _gate.
    Dictionary<string, VSCSLine> _linesById = new();
    IReadOnlyList<CoordinationLine> _snapshot = [];
    bool _started;

    public string Id => ProviderId;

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

    // Pressing a line's key does what it does on vatSys's own VSCS (VSCSControlDX.OnMouseUp): call a closed line and
    // answer an inbound one only while the voice path can open, and hang up an open or outbound one. Audio.Call and
    // Audio.Answer do not check the voice path themselves. Without it (the simulator has no Mumble connection), they
    // leave a Mumble voice target that vatSys's Mumble code later sends on a null connection, which ends vatSys.

    public Task Call(string lineId, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            var line = GetLine(lineId);
            if (line.State != VSCSLineStates.Closed)
                return;

            EnsureVoicePath(line);
            Audio.Call(line);
        });
    }

    public Task Answer(string lineId, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            var line = GetLine(lineId);
            if (line.State != VSCSLineStates.Inbound)
                return;

            EnsureVoicePath(line);
            Audio.Answer(line);
        });
    }

    public Task HangUp(string lineId, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            // vatSys has no way to reject a call: its own VSCS only closes open and outbound lines. Audio.HangUp closes
            // the line and sends vatSys's landline end whatever the line's state, and the caller's vatSys closes its
            // line on that. So a ringing coldline is rejected by hanging it up, and a hotline once it has opened by
            // itself. Closing an inbound line only mutes a voice path that never opened, which needs no Mumble
            // connection.
            var line = GetLine(lineId);
            if (line.State is VSCSLineStates.Open or VSCSLineStates.Outbound or VSCSLineStates.Inbound)
            {
                Audio.HangUp(line);
            }
        });
    }

    // As vatSys's own VSCS checks before opening a line: the other controller takes vatSys's voice calls, and vatSys's
    // voice (Mumble) is connected
    static void EnsureVoicePath(VSCSLine line)
    {
        if (line.ATC is not { Mumble: true })
            throw new InvalidOperationException($"{line.Name} cannot take VSCS calls");

        if (!MumbleConnected.Value())
            throw new InvalidOperationException("vatSys's VSCS voice is not connected");
    }

    // vatsys.Mumble is internal; its static IsConnected is public. If it is not there, vatSys has changed, so do not open
    // lines rather than risk the crash.
    static readonly Lazy<Func<bool>> MumbleConnected = new(() =>
    {
        var property = typeof(Audio).Assembly.GetType("vatsys.Mumble")
            ?.GetProperty("IsConnected", BindingFlags.Public | BindingFlags.Static);
        return property?.GetGetMethod() is { } getter && getter.ReturnType == typeof(bool)
            ? (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), getter)
            : () => false;
    });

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
            var found = new List<(VSCSLine Line, CoordinationLine Coordination)>();
            foreach (var line in Audio.VSCSLines.ToArray())
            {
                if (line is null || line.Type == VSCSLineTypes.None)
                    continue;

                // IDs in vatSys's own order, so they do not change with the sorting below
                var id = UniqueId(linesById, $"{line.Type}:{line.Name}");
                linesById.Add(id, line);
                line.StateChanged += OnLineStateChanged;
                found.Add((line, ToLine(id, line)));
            }

            // The order of vatSys's own VSCS (VSCSControlDX.PaintCoordPage): the hotlines, then the coldlines, each
            // sorted by the text of their keys. Then the monitor lines, which vatSys has on a page of their own, sorted
            // the same way.
            var snapshot = found
                .OrderBy(f => f.Line.Type switch
                {
                    VSCSLineTypes.Hotline => 0,
                    VSCSLineTypes.Coldline => 1,
                    _ => 2
                })
                .ThenBy(f => KeyText(f.Line), StringComparer.CurrentCulture)
                .Select(f => f.Coordination)
                .ToList();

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

        bus.Publish(new ProviderLinesChanged(ProviderId));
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

        // The key shows the position ID (SAN), not the callsign, as on the real console. The callsign of whoever is
        // at the other end goes with the line, for the key's tooltip.
        var label = new List<string>();
        var positionId = PositionIds.ForLine(line);
        if (positionId is not null)
        {
            label.Add(positionId);
        }

        return new CoordinationLine(
            new LineKey(ProviderId, id),
            label,
            callsign,
            ToType(line.Type),
            ToState(line.State),
            Available: callsign is not null || line.External,
            Facility: FacilityOf(line, callsign));
    }

    // The text vatSys sorts its keys by (VSCSControlDX.GetLineButtonText): the sector's name in capitals, or else the
    // line's name, with its underscores as line breaks
    static string KeyText(VSCSLine line)
    {
        return line.Sector is { } sector
            ? (sector.Name ?? string.Empty).ToUpperInvariant()
            : (line.Name ?? string.Empty).Replace('_', '\n');
    }

    // The kind of position at the other end, from the callsign of the line's sector in the profile (BN-SS_CTR), else
    // the line's name, else whoever is online there
    static Facility FacilityOf(VSCSLine line, string? callsign)
    {
        foreach (var candidate in new[] { line.Sector?.Callsign, line.Name, callsign })
        {
            var facility = Facilities.FromCallsign(candidate);
            if (facility != Facility.Unknown)
                return facility;
        }

        return Facility.Unknown;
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
