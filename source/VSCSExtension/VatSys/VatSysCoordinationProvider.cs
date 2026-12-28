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
/// <remarks>
/// vatSys has no call queue, rejection, or busy state, so this makes up the VSCS's rules
/// (<see cref="ICoordinationProvider"/>) from vatSys's line states:
/// <list type="bullet">
/// <item>Unless the settings allow simultaneous calls (<see cref="CoordinationSettings.CanHaveSimultaneousCalls"/>), a
/// hotline that opens by itself while another hotline or coldline is open is rejected: it is reported as
/// closed from the change it opens in, and hung up once vatSys is done taking it in, which closes the caller's line at
/// once. vatSys's ring tone is silenced for it, so the controller hears nothing.</item>
/// <item>The inbound calls are queued in the order they rang in.</item>
/// <item>A call this controller makes that closes by itself within <see cref="RejectedCallLength"/> of starting was
/// rejected by the other end, so its line is busy for <see cref="BusyShownFor"/>, or until it is used again.</item>
/// </list>
/// <para>
/// With <see cref="CoordinationSettings.ShouldIncludeSectorLines"/>, each sector another controller has while its own
/// position is offline (<see cref="SectorOwnership"/>) gets a hotline and a coldline of its own, as that controller's
/// lines are. vatSys has one line to each controller, so a call on a sector line goes out on the controller's line, and
/// shows on the sector line, the controller's line idle, until it is over. A call that comes in rings on the
/// controller's line: vatSys cannot tell which sector it was made to.
/// </para>
/// </remarks>
sealed class VatSysCoordinationProvider(
    IMessageBus bus,
    TimeProvider time,
    ISettingsProvider<CoordinationSettings> settings,
    ILogger<VatSysCoordinationProvider> logger)
    : ICoordinationProvider, IStartable, IDisposable
{
    public const string ProviderId = "vatsys";

    /// <summary>A call this controller makes that closes by itself sooner than this was rejected.</summary>
    static readonly TimeSpan RejectedCallLength = TimeSpan.FromMilliseconds(500);

    /// <summary>How long a line whose call was rejected shows as busy.</summary>
    static readonly TimeSpan BusyShownFor = TimeSpan.FromSeconds(5);

    readonly object _gate = new();

    // Only changed on vatSys's UI thread. _snapshot is read from any thread, under _gate.
    Dictionary<string, VSCSLine> _linesById = new();
    IReadOnlyList<CoordinationLine> _snapshot = [];
    bool _started;

    // The calls, as the rules see them. Only used on vatSys's UI thread.
    // Each line's state as last read
    readonly Dictionary<string, LineState> _states = new(StringComparer.Ordinal);
    // The lines this controller is calling out on, and when each call started
    readonly Dictionary<string, DateTimeOffset> _calling = new(StringComparer.Ordinal);
    // The lines hung up from here since they were last closed: by the controller, or rejected
    readonly HashSet<string> _hungUp = new(StringComparer.Ordinal);
    // The rejected calls, reported as closed until they are
    readonly HashSet<string> _rejected = new(StringComparer.Ordinal);
    // The busy lines, and when each stops being busy
    readonly Dictionary<string, DateTimeOffset> _busyUntil = new(StringComparer.Ordinal);
    // The inbound calls, first in line first
    readonly List<string> _queue = [];
    // What puts back the ring tones silenced for the calls just rejected
    readonly List<Action> _silencedTones = [];
    // The sector lines, each with the ID of the controller's line it calls on
    Dictionary<string, string> _sectorLines = new(StringComparer.Ordinal);
    // The sectors the sector lines were last made for
    IReadOnlyList<CoveredSector> _covered = [];
    // The lines with a call this controller made on a sector line, and that sector line, which shows the call
    readonly Dictionary<string, string> _routes = new(StringComparer.Ordinal);
    ITimer? _busyEnds;
    // Set on the bus's thread, read on vatSys's UI thread: a plain field, as a call that reads it just before a change
    // was taken by the settings as they were
    bool _canHaveSimultaneousCalls;
    // Set on the bus's thread, read on vatSys's UI thread, which refreshes the lines when it changes
    bool _shouldIncludeSectorLines;
    IDisposable? _settingsSubscription;

    public string Id => ProviderId;

    /// <summary>
    /// Starts following vatSys's lines. Call on vatSys's UI thread.
    /// </summary>
    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        var loaded = settings.Load();
        _canHaveSimultaneousCalls = loaded.CanHaveSimultaneousCalls;
        _shouldIncludeSectorLines = loaded.ShouldIncludeSectorLines;
        _settingsSubscription = bus.Subscribe<CoordinationSettingsChanged>(m =>
        {
            _canHaveSimultaneousCalls = m.Settings.CanHaveSimultaneousCalls;
            if (_shouldIncludeSectorLines != m.Settings.ShouldIncludeSectorLines)
            {
                _shouldIncludeSectorLines = m.Settings.ShouldIncludeSectorLines;
                VatSysThread.Run(Refresh);
            }
        });
        Audio.VSCSLinesChanged += OnVatSysLinesChanged;
        Network.OnlineATCChanged += OnOnlineAtcChanged;
        MMI.SectorsControlledChanged += OnSectorsControlledChanged;
        _busyEnds = time.CreateTimer(_ => VatSysThread.Run(Refresh), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        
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
            var target = TargetOf(lineId);
            var line = GetLine(target);
            if (line.State != VSCSLineStates.Closed)
            {
                return;
            }

            EnsureVoicePath(line);

            // Before vatSys changes the line, so the call shows on the key it was made on from the start
            if (target != lineId)
            {
                _routes[target] = lineId;
            }
            else
            {
                _routes.Remove(target);
            }

            Audio.Call(line);
        });
    }

    public Task Answer(string lineId, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            var line = GetLine(TargetOf(lineId));
            if (line.State != VSCSLineStates.Inbound)
            {
                return;
            }

            EnsureVoicePath(line);

            // Only one landline call at a time, unless the settings allow more: answering ends the call that is open, or
            // being made
            foreach (var other in _linesById)
            {
                if (!_canHaveSimultaneousCalls
                    && other.Value != line
                    && other.Value.Type is VSCSLineTypes.Hotline or VSCSLineTypes.Coldline
                    && other.Value.State is VSCSLineStates.Open or VSCSLineStates.Outbound)
                {
                    _hungUp.Add(other.Key);
                    Audio.HangUp(other.Value);
                }
            }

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
            var target = TargetOf(lineId);
            var line = GetLine(target);
            if (line.State is VSCSLineStates.Open or VSCSLineStates.Outbound or VSCSLineStates.Inbound)
            {
                _hungUp.Add(target);
                Audio.HangUp(line);
            }
        });
    }

    // As vatSys's own VSCS checks before opening a line: the other controller takes vatSys's voice calls, and vatSys's
    // voice (Mumble) is connected
    static void EnsureVoicePath(VSCSLine line)
    {
        if (line.ATC is not { Mumble: true })
        {
            throw new InvalidOperationException($"{line.Name} cannot take VSCS calls");
        }

        if (!MumbleConnected.Value())
        {
            throw new InvalidOperationException("vatSys's VSCS voice is not connected");
        }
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

    // The ID of the vatSys line a line's calls go out on: the controller's line, for a sector line
    string TargetOf(string lineId) => _sectorLines.TryGetValue(lineId, out var target) ? target : lineId;

    void OnVatSysLinesChanged(object? sender, EventArgs e) => Refresh();

    // vatSys raises these on its network thread, and the controllers' details change often: the lines are only made
    // again when the sectors they have change
    void OnOnlineAtcChanged(object? sender, Network.ATCUpdateEventArgs e) => VatSysThread.Run(RefreshIfSectorsChanged);

    void OnSectorsControlledChanged(object? sender, EventArgs e) => VatSysThread.Run(RefreshIfSectorsChanged);

    void RefreshIfSectorsChanged()
    {
        if (!_started || !_shouldIncludeSectorLines)
        {
            return;
        }

        IReadOnlyList<CoveredSector> covered;
        try
        {
            covered = FindCoveredSectors();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Cannot read who has the sectors");
            return;
        }

        if (!covered.SequenceEqual(_covered))
        {
            Refresh();
        }
    }

    void OnLineStateChanged(object? sender, EventArgs e) => Refresh();

    // Runs on vatSys's UI thread: vatSys raises its events there.
    void Refresh()
    {
        if (!_started)
        {
            return;
        }

        // vatSys plays a line's ring tone just after it raises the line's StateChanged, so by the next change it has
        // played. A hotline's next change is vatSys opening it, straight after.
        RestoreTones();

        List<(string Id, VSCSLine Line)> reject;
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
                {
                    continue;
                }

                // IDs in vatSys's own order, so they do not change with the sorting below
                var id = UniqueId(linesById, $"{line.Type}:{line.Name}");
                linesById.Add(id, line);
                line.StateChanged += OnLineStateChanged;
                found.Add((line, ToLine(id, line)));
            }

            var lines = found.Select(f => f.Coordination).ToList();
            var now = time.GetUtcNow();
            reject = ApplyRules(lines, now).Select(id => (id, linesById[id])).ToList();
            foreach (var (_, line) in reject)
            {
                // Rejected as it rings in: vatSys has yet to play its ring tone
                if (line.State == VSCSLineStates.Inbound && VatSysBridge.SilenceRingTone(line.Type) is { } restore)
                {
                    _silencedTones.Add(restore);
                }
            }

            lines = Show(lines);

            // The order of vatSys's own VSCS (VSCSControlDX.PaintCoordPage): the hotlines, then the coldlines, each
            // sorted by the text of their keys. Then the monitor lines, which vatSys has on a page of their own, sorted
            // the same way. A sector line sorts as a key with the sector's name.
            var order = found.ToDictionary(
                f => f.Coordination.Key.Id,
                f => (Type: f.Line.Type, Text: KeyText(f.Line)),
                StringComparer.Ordinal);
            var covered = _shouldIncludeSectorLines ? FindCoveredSectors() : [];
            var sectorLines = new List<SectorLine>();
            foreach (var sector in covered)
            {
                foreach (var (line, coordination) in found)
                {
                    if (line.Type is not (VSCSLineTypes.Hotline or VSCSLineTypes.Coldline)
                        || !string.Equals(line.Name, sector.Controller, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var id = $"Sector:{line.Type}:{sector.Callsign}";
                    if (!order.ContainsKey(id))
                    {
                        order.Add(id, (line.Type, sector.Name.ToUpperInvariant()));
                        sectorLines.Add(new SectorLine(id, coordination.Key.Id, sector));
                    }
                }
            }

            var snapshot = Route(lines, sectorLines)
                .OrderBy(l => order[l.Key.Id].Type switch
                {
                    VSCSLineTypes.Hotline => 0,
                    VSCSLineTypes.Coldline => 1,
                    _ => 2
                })
                .ThenBy(l => order[l.Key.Id].Text, StringComparer.CurrentCulture)
                .ToList();

            _linesById = linesById;
            _sectorLines = sectorLines.ToDictionary(s => s.Id, s => s.LineId, StringComparer.Ordinal);
            _covered = covered;
            lock (_gate)
            {
                _snapshot = snapshot;
            }

            _busyEnds?.Change(
                _busyUntil.Count == 0 ? Timeout.InfiniteTimeSpan : Max(_busyUntil.Values.Min() - now, TimeSpan.Zero),
                Timeout.InfiniteTimeSpan);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cannot read the vatSys lines");
            return;
        }

        bus.Publish(new ProviderLinesChanged(ProviderId));

        // Once vatSys is done taking the calls in: it may still be opening a hotline when it raises the line's event,
        // and hanging up changes the lines again
        foreach (var (id, line) in reject)
        {
            _ = Task.Run(() => VatSysThread.Run(() => Reject(id, line)));
        }
    }

    static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    void RestoreTones()
    {
        // Last silenced first, so a tone silenced twice ends up as vatSys's own
        for (var i = _silencedTones.Count - 1; i >= 0; i--)
        {
            try
            {
                _silencedTones[i]();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Cannot put back vatSys's ring tone");
            }
        }

        _silencedTones.Clear();
    }

    // Takes in the lines' changes, and returns the IDs of the calls to reject. The calls there already when the lines
    // are first read are not rejected.
    List<string> ApplyRules(IReadOnlyList<CoordinationLine> lines, DateTimeOffset now)
    {
        var first = _states.Count == 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // Hotlines that have just opened (or rung) by themselves
        var arrived = new List<string>();
        foreach (var line in lines)
        {
            var id = line.Key.Id;
            seen.Add(id);
            var before = _states.TryGetValue(id, out var state) ? state : LineState.Idle;
            _states[id] = line.State;
            if (before == line.State)
            {
                continue;
            }

            if (line.State == LineState.Idle)
            {
                if (_calling.TryGetValue(id, out var started)
                    && !_hungUp.Contains(id)
                    && now - started < RejectedCallLength)
                {
                    _busyUntil[id] = now + BusyShownFor;
                }

                Forget(id);
                continue;
            }

            _busyUntil.Remove(id);
            if (line.State == LineState.Outgoing && before == LineState.Idle)
            {
                _calling[id] = now;
            }

            // A hotline this controller calls opens too, but goes out first
            if (line.Type == LineType.Hotline
                && line.State is LineState.Connected or LineState.Incoming
                && before is LineState.Idle or LineState.Incoming
                && !_calling.ContainsKey(id))
            {
                arrived.Add(id);
            }
        }

        foreach (var id in _states.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _states.Remove(id);
            _busyUntil.Remove(id);
            Forget(id);
        }

        foreach (var id in _busyUntil.Where(b => b.Value <= now).Select(b => b.Key).ToList())
        {
            _busyUntil.Remove(id);
        }

        // A call made on a sector line shows there until it is over and the line no longer busy, or a call rings in
        foreach (var id in _routes.Keys.ToList())
        {
            if (!_states.TryGetValue(id, out var state)
                || state == LineState.Incoming
                || (state == LineState.Idle && !_busyUntil.ContainsKey(id)))
            {
                _routes.Remove(id);
            }
        }

        var reject = new List<string>();
        if (!first && !_canHaveSimultaneousCalls)
        {
            var connected = lines.Any(l =>
                l.Type is LineType.Hotline or LineType.Coldline
                && l.State == LineState.Connected
                && !arrived.Contains(l.Key.Id)
                && !_rejected.Contains(l.Key.Id));
            foreach (var id in arrived)
            {
                if (connected)
                {
                    reject.Add(id);
                    _rejected.Add(id);
                    _hungUp.Add(id);
                }

                connected = true;
            }
        }

        // The queue: the calls that stopped ringing leave it, and those that started join its end
        var ringing = lines
            .Where(l => l.State == LineState.Incoming && !_rejected.Contains(l.Key.Id))
            .Select(l => l.Key.Id)
            .ToList();
        _queue.RemoveAll(id => !ringing.Contains(id));
        _queue.AddRange(ringing.Where(id => !_queue.Contains(id)));

        return reject;
    }

    // The lines as the rules have them: the rejected calls closed, the busy lines busy, and the inbound calls with their
    // places in the queue
    List<CoordinationLine> Show(IReadOnlyList<CoordinationLine> lines)
    {
        return lines
            .Select(l =>
                _rejected.Contains(l.Key.Id) ? l with { State = LineState.Idle } :
                l.State == LineState.Idle && _busyUntil.ContainsKey(l.Key.Id) ? l with { Busy = true } :
                l.State == LineState.Incoming && _queue.IndexOf(l.Key.Id) is >= 0 and var place
                    ? l with { QueuePosition = place }
                    : l)
            .ToList();
    }

    // A line to a sector another controller has, which calls on that controller's line (LineId)
    sealed record SectorLine(string Id, string LineId, CoveredSector Sector);

    // The lines with the sector lines added: a call made on a sector line shows on it, and its controller's line shows
    // idle; every other sector line shows idle
    List<CoordinationLine> Route(List<CoordinationLine> lines, IReadOnlyList<SectorLine> sectorLines)
    {
        // A sector line that has gone, or now calls another controller, gives its call back to the controller's line
        foreach (var route in _routes.ToList())
        {
            if (!sectorLines.Any(s => s.Id == route.Value && s.LineId == route.Key))
            {
                _routes.Remove(route.Key);
            }
        }

        var routed = lines.Select(l => _routes.ContainsKey(l.Key.Id) ? Quiet(l) : l).ToList();
        var byId = lines.ToDictionary(l => l.Key.Id, StringComparer.Ordinal);
        foreach (var sectorLine in sectorLines)
        {
            var line = byId[sectorLine.LineId];
            var shown = _routes.TryGetValue(sectorLine.LineId, out var on) && on == sectorLine.Id ? line : Quiet(line);
            routed.Add(shown with
            {
                Key = new LineKey(ProviderId, sectorLine.Id),
                Label = [sectorLine.Sector.Name],
                Facility = Facilities.FromCallsign(sectorLine.Sector.Callsign),
                IsSectorLine = true,
            });
        }

        return routed;
    }

    static CoordinationLine Quiet(CoordinationLine line) =>
        line with { State = LineState.Idle, Busy = false, QueuePosition = null };

    // The sectors other controllers have while their own positions are offline, from the profile, the controllers
    // online, and the sectors each reported owning (SectorDetails, which vatSys asks a controller for once, when it
    // first sees them)
    static IReadOnlyList<CoveredSector> FindCoveredSectors()
    {
        if (!SectorsVolumes.Loaded)
        {
            return [];
        }

        var sectors = SectorsVolumes.Sectors
            .Where(s => s is not null && !s.IsDummy)
            .Select(s => new ProfileSector(
                s.Name ?? string.Empty,
                s.Callsign ?? string.Empty,
                (s.SubSectors ?? []).Where(r => r?.Name is not null).Select(r => r.Name).ToList()))
            .ToList();
        var controllers = (Network.GetOnlineATCs ?? [])
            .Where(a => a is not null && a.IsRealATC && !string.IsNullOrWhiteSpace(a.Callsign))
            .Select(a => new OnlineController(a.Callsign, ReportedSectors(a.SectorDetails)))
            .ToList();
        var own = MMI.SectorsControlled
            .Where(s => s is not null && !s.IsDummy && s.Name is not null)
            .Select(s => s.Name)
            .Concat(sectors
                .Where(s => string.Equals(s.Callsign, Network.Callsign, StringComparison.OrdinalIgnoreCase))
                .Select(s => s.Name))
            .ToList();
        return SectorOwnership.FindCovered(sectors, controllers, own);
    }

    // vatSys's sector details: the sector names, joined by slashes
    static IReadOnlyList<string>? ReportedSectors(string? details)
    {
        if (string.IsNullOrWhiteSpace(details))
        {
            return null;
        }

        return details!.Split('/').Select(n => n.Trim()).Where(n => n.Length > 0).ToList();
    }

    void Forget(string id)
    {
        _calling.Remove(id);
        _hungUp.Remove(id);
        _rejected.Remove(id);
    }

    // vatSys has no way to reject a call, so the hotline, which vatSys has opened, is hung up
    void Reject(string id, VSCSLine line)
    {
        try
        {
            if (line.State is VSCSLineStates.Open or VSCSLineStates.Inbound)
            {
                Audio.HangUp(line);
                logger.LogInformation("Rejected the call on {Line}: a line is open", id);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Cannot reject the call on {Line}", id);
        }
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
            {
                return facility;
            }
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
        {
            return;
        }

        _started = false;

        _settingsSubscription?.Dispose();
        _settingsSubscription = null;
        RestoreTones();
        Audio.VSCSLinesChanged -= OnVatSysLinesChanged;
        Network.OnlineATCChanged -= OnOnlineAtcChanged;
        MMI.SectorsControlledChanged -= OnSectorsControlledChanged;
        foreach (var line in _linesById.Values)
        {
            line.StateChanged -= OnLineStateChanged;
        }

        _linesById.Clear();
        _sectorLines.Clear();
        _covered = [];
        _routes.Clear();

        _busyEnds?.Dispose();
        _busyEnds = null;
        _states.Clear();
        _calling.Clear();
        _hungUp.Clear();
        _rejected.Clear();
        _busyUntil.Clear();
        _queue.Clear();
    }

    // StopAsync normally stops the provider first, on the UI thread
    public void Dispose()
    {
        VatSysThread.Run(Stop);
    }
}
