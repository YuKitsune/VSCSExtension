using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Coordination.Messages;

namespace VSCSExtension.Core.Coordination;

/// <summary>
/// The calls of this session, newest first, worked out from the lines' states as they change: a line that starts
/// ringing in is an incoming call, one that starts ringing out an outgoing call, and either is answered once it
/// connects. A line that connects at once (a hotline) is outgoing if this controller called it, and incoming if not.
/// Follows <see cref="LinesChanged"/> and <see cref="LineDialled"/>, and publishes <see cref="CallHistoryChanged"/>.
/// </summary>
public sealed class CallHistory : IDisposable
{
    /// <summary>The most calls kept. The oldest go first.</summary>
    public const int MaxCalls = 100;

    // How long after this controller calls a line its connecting counts as the outgoing call
    static readonly TimeSpan DialledWindow = TimeSpan.FromSeconds(10);

    readonly TimeProvider _time;
    readonly IMessageBus _bus;
    readonly IDisposable[] _subscriptions;
    readonly object _gate = new();
    readonly List<CallRecord> _calls = [];
    readonly Dictionary<LineKey, LineState> _states = [];
    readonly Dictionary<LineKey, long> _current = [];
    readonly Dictionary<LineKey, DateTimeOffset> _dialled = [];
    long _nextId = 1;

    public CallHistory(TimeProvider time, IMessageBus bus)
    {
        _time = time;
        _bus = bus;
        _subscriptions =
        [
            bus.Subscribe<LinesChanged>(m => Update(m.Lines)),
            bus.Subscribe<LineDialled>(m => NoteDialled(m.Line)),
        ];
    }

    /// <summary>The calls, newest first.</summary>
    public IReadOnlyList<CallRecord> GetCalls()
    {
        lock (_gate)
        {
            return _calls.ToList();
        }
    }

    /// <summary>Forgets the calls. A call still going on is not recorded again.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _calls.Clear();
            _current.Clear();
            Publish();
        }
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
    }

    // This controller called the line, so the call it makes counts as outgoing
    void NoteDialled(LineKey line)
    {
        lock (_gate)
        {
            _dialled[line] = _time.GetUtcNow();
        }
    }

    // Takes in the lines as they are now, and records the calls their changes make
    void Update(IReadOnlyList<CoordinationLine> lines)
    {
        lock (_gate)
        {
            var changed = false;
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

            if (changed) Publish();
        }
    }

    // Under _gate, so the calls are published in the order they changed
    void Publish() => _bus.Publish(new CallHistoryChanged(_calls.ToList()));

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
