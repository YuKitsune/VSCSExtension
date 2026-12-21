namespace VSCSExtension.Core.Coordination;

/// <summary>Which way a call went.</summary>
public enum CallDirection
{
    /// <summary>The other end called this controller.</summary>
    Incoming,

    /// <summary>This controller called the other end.</summary>
    Outgoing
}

/// <summary>
/// A call in the history, as the telephone page's call list shows it.
/// </summary>
/// <param name="Id">The entry's ID, unique while the extension runs.</param>
/// <param name="Line">The line the call was on.</param>
/// <param name="Name">The position at the other end, as its key shows it.</param>
/// <param name="Callsign">The callsign at the other end, if one was known.</param>
/// <param name="Direction">Which way the call went.</param>
/// <param name="Time">When the call started.</param>
/// <param name="Answered">The voice path opened.</param>
/// <param name="Ended">The call is over.</param>
public sealed record CallRecord(
    long Id,
    LineKey Line,
    string Name,
    string? Callsign,
    CallDirection Direction,
    DateTimeOffset Time,
    bool Answered,
    bool Ended);

/// <summary>
/// The calls of this session, newest first, worked out from the lines' states as they change: a line that starts
/// ringing in is an incoming call, one that starts ringing out an outgoing call, and either is answered once it
/// connects. A line that connects at once (a hotline) is outgoing if this controller called it, and incoming if not.
/// </summary>
public sealed class CallHistory
{
    /// <summary>The most calls kept. The oldest go first.</summary>
    public const int MaxCalls = 100;

    // How long after this controller calls a line its connecting counts as the outgoing call
    static readonly TimeSpan DialledWindow = TimeSpan.FromSeconds(10);

    readonly TimeProvider _time;
    readonly object _gate = new();
    readonly List<CallRecord> _calls = [];
    readonly Dictionary<LineKey, LineState> _states = [];
    readonly Dictionary<LineKey, long> _current = [];
    readonly Dictionary<LineKey, DateTimeOffset> _dialled = [];
    long _nextId = 1;

    public CallHistory(TimeProvider time)
    {
        _time = time;
    }

    /// <summary>Raised when the calls change.</summary>
    public event EventHandler? Changed;

    /// <summary>The calls, newest first.</summary>
    public IReadOnlyList<CallRecord> GetCalls()
    {
        lock (_gate)
        {
            return _calls.ToList();
        }
    }

    /// <summary>Notes that this controller called the line, so the call it makes counts as outgoing.</summary>
    public void NoteDialled(LineKey line)
    {
        lock (_gate)
        {
            _dialled[line] = _time.GetUtcNow();
        }
    }

    /// <summary>Takes in the lines as they are now, and records the calls their changes make.</summary>
    public void Update(IReadOnlyList<CoordinationLine> lines)
    {
        var changed = false;
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            var seen = new HashSet<LineKey>();
            foreach (var line in lines)
            {
                // Listening to an ATIS is not a call
                if (line.Type == LineType.AtisMonitor)
                {
                    continue;
                }

                seen.Add(line.Key);
                var before = _states.TryGetValue(line.Key, out var state) ? state : LineState.Idle;
                _states[line.Key] = line.State;
                if (before != line.State)
                {
                    changed |= Apply(line, before, now);
                }
            }

            // A line that went away ends its call
            foreach (var key in _states.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                _states.Remove(key);
                changed |= End(key);
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Forgets the calls. A call still going on is not recorded again.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _calls.Clear();
            _current.Clear();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    bool Apply(CoordinationLine line, LineState before, DateTimeOffset now)
    {
        switch (line.State)
        {
            case LineState.Idle:
                return End(line.Key);

            case LineState.Connected when _current.ContainsKey(line.Key):
                return Update(line.Key, call => call.Answered ? call : call with { Answered = true });

            case LineState.Incoming or LineState.Outgoing or LineState.Connected when before == LineState.Idle:
                var direction = line.State switch
                {
                    LineState.Incoming => CallDirection.Incoming,
                    LineState.Outgoing => CallDirection.Outgoing,
                    _ => _dialled.TryGetValue(line.Key, out var at) && now - at <= DialledWindow
                        ? CallDirection.Outgoing
                        : CallDirection.Incoming
                };
                _dialled.Remove(line.Key);

                var record = new CallRecord(
                    _nextId++,
                    line.Key,
                    line.Label.Count > 0 ? string.Join(" ", line.Label) : line.Callsign ?? line.Key.Id,
                    line.Callsign,
                    direction,
                    now,
                    Answered: line.State == LineState.Connected,
                    Ended: false);
                _calls.Insert(0, record);
                _current[line.Key] = record.Id;
                if (_calls.Count > MaxCalls)
                {
                    _calls.RemoveRange(MaxCalls, _calls.Count - MaxCalls);
                }

                return true;

            default:
                return false;
        }
    }

    bool End(LineKey line)
    {
        if (!_current.TryGetValue(line, out _))
        {
            return false;
        }

        var changed = Update(line, call => call with { Ended = true });
        _current.Remove(line);
        return changed;
    }

    bool Update(LineKey line, Func<CallRecord, CallRecord> change)
    {
        var id = _current[line];
        var index = _calls.FindIndex(c => c.Id == id);
        if (index < 0)
        {
            return false;
        }

        var updated = change(_calls[index]);
        if (updated == _calls[index])
        {
            return false;
        }

        _calls[index] = updated;
        return true;
    }
}
