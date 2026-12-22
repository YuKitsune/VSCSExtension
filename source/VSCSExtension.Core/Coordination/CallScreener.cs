using VSCSExtension.Core.Coordination.Messages;

namespace VSCSExtension.Core.Coordination;

/// <summary>
/// Screens the calls as the lines change, before the lines are published, and keeps the call queue:
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Only one landline call (hotline or coldline) is connected at a time. A hotline that opens by itself while the
/// controller is on a landline call is rejected: it is shown as idle from the change it arrives in, and is hung up, so
/// the controller never sees it, and the caller's line closes at once. One that opens while none is connected stays
/// open, as vatSys does.</item>
/// <item>A call that rings in joins the call queue, after the calls already in it
/// (<see cref="CoordinationLine.QueuePosition"/>). The queue has no limit.</item>
/// <item>An outgoing call that ends by itself (not hung up from here) within <see cref="RejectedCallLength"/> of
/// starting was rejected by the other end. Its line is <see cref="CoordinationLine.Busy"/> for
/// <see cref="BusyShownFor"/>, or until it is used again.</item>
/// </list>
/// <para>Not thread-safe: <see cref="CoordinationService"/> calls it under its lock.</para>
/// </remarks>
sealed class CallScreener
{
    /// <summary>An outgoing call that ends by itself sooner than this was rejected, and shows as busy.</summary>
    public static readonly TimeSpan RejectedCallLength = TimeSpan.FromMilliseconds(250);

    /// <summary>How long a line shows as busy.</summary>
    public static readonly TimeSpan BusyShownFor = TimeSpan.FromSeconds(5);

    // Each line's state from its provider, as last taken in
    readonly Dictionary<LineKey, LineState> _states = [];
    // The lines this controller is calling out on, and when each call started
    readonly Dictionary<LineKey, DateTimeOffset> _calling = [];
    // The lines hung up from here since they were last idle: the controller ended the call, or it was rejected
    readonly HashSet<LineKey> _hungUp = [];
    // The rejected calls, shown as idle until their lines are
    readonly HashSet<LineKey> _rejected = [];
    // The busy lines, and when each stops being busy
    readonly Dictionary<LineKey, DateTimeOffset> _busyUntil = [];
    // The calls ringing in, first in line first
    readonly List<LineKey> _queue = [];
    bool _takenIn;

    /// <summary>When the next busy line stops being busy, if any is busy.</summary>
    public DateTimeOffset? NextBusyEnd => _busyUntil.Count == 0 ? null : _busyUntil.Values.Min();

    /// <summary>The controller is hanging up the line, so its call ending is not a rejection.</summary>
    public void HungUp(LineKey key) => _hungUp.Add(key);

    /// <summary>
    /// Takes in the lines as their providers have them now, and returns the calls to reject. Calls already there the
    /// first time are not rejected, and join the queue in the order of the lines.
    /// </summary>
    public IReadOnlyList<LineKey> Update(IReadOnlyList<CoordinationLine> lines, DateTimeOffset now)
    {
        var first = !_takenIn;
        _takenIn = true;
        var seen = new HashSet<LineKey>();
        // Hotlines that have just opened (or rung) by themselves
        var arrived = new List<LineKey>();
        foreach (var line in lines)
        {
            seen.Add(line.Key);
            var before = _states.TryGetValue(line.Key, out var state) ? state : LineState.Idle;
            _states[line.Key] = line.State;
            if (before == line.State)
            {
                continue;
            }

            if (line.State == LineState.Idle)
            {
                if (_calling.TryGetValue(line.Key, out var started)
                    && !_hungUp.Contains(line.Key)
                    && now - started < RejectedCallLength)
                {
                    _busyUntil[line.Key] = now + BusyShownFor;
                }

                Forget(line.Key);
                continue;
            }

            _busyUntil.Remove(line.Key);
            if (line.State == LineState.Outgoing && before == LineState.Idle)
            {
                _calling[line.Key] = now;
            }

            // A hotline this controller called opens too, but goes out first
            if (line.Type == LineType.Hotline
                && line.State is LineState.Connected or LineState.Incoming
                && before is LineState.Idle or LineState.Incoming
                && !_calling.ContainsKey(line.Key))
            {
                arrived.Add(line.Key);
            }
        }

        foreach (var key in _states.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _states.Remove(key);
            _busyUntil.Remove(key);
            Forget(key);
        }

        foreach (var key in _busyUntil.Where(b => b.Value <= now).Select(b => b.Key).ToList())
        {
            _busyUntil.Remove(key);
        }

        var reject = new List<LineKey>();
        if (!first)
        {
            var connected = lines.Any(l =>
                l.Type is LineType.Hotline or LineType.Coldline
                && l.State == LineState.Connected
                && !arrived.Contains(l.Key)
                && !_rejected.Contains(l.Key));
            foreach (var key in arrived)
            {
                if (connected)
                {
                    reject.Add(key);
                    _rejected.Add(key);
                    _hungUp.Add(key);
                }

                connected = true;
            }
        }

        // The queue: the calls that stopped ringing leave it, and those that started join its end
        var ringing = lines
            .Where(l => l.State == LineState.Incoming && !_rejected.Contains(l.Key))
            .Select(l => l.Key)
            .ToList();
        _queue.RemoveAll(k => !ringing.Contains(k));
        _queue.AddRange(ringing.Where(k => !_queue.Contains(k)));

        return reject;
    }

    /// <summary>
    /// The lines as the controller sees them: the rejected calls idle, the busy lines busy, and the calls ringing in
    /// with their places in the queue.
    /// </summary>
    public IReadOnlyList<CoordinationLine> Show(IReadOnlyList<CoordinationLine> lines)
    {
        if (_rejected.Count == 0 && _busyUntil.Count == 0 && _queue.Count == 0)
        {
            return lines;
        }

        return lines
            .Select(l =>
                _rejected.Contains(l.Key) ? l with { State = LineState.Idle } :
                l.State == LineState.Idle && _busyUntil.ContainsKey(l.Key) ? l with { Busy = true } :
                l.State == LineState.Incoming && _queue.IndexOf(l.Key) is >= 0 and var place ? l with { QueuePosition = place } :
                l)
            .ToList();
    }

    void Forget(LineKey key)
    {
        _calling.Remove(key);
        _hungUp.Remove(key);
        _rejected.Remove(key);
    }
}
