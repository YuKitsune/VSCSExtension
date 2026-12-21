using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Core.Afk;

/// <summary>
/// The AFK key: away from the keyboard.
/// <list type="bullet">
/// <item>Turning it on or off publishes <see cref="AfkChanged"/>: PLAY BACK keeps what is recorded while away until the
/// usual keep time after AFK is turned off.</item>
/// <item>Turns on the controller's Request Break (<see cref="IRequestBreak"/>), as soon as they're connected as ATC if
/// they aren't yet. Turning AFK off turns Request Break off.</item>
/// <item>Turning Request Break off yourself (in vatSys's Tools menu) turns AFK off too.</item>
/// </list>
/// Always off when vatSys starts.
/// </summary>
/// <remarks>Thread-safe: the UIs' commands arrive on the web server's threads.</remarks>
public sealed class AfkService : IDisposable
{
    static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(200);

    // Older times away can't have recordings left next to them (line calls are kept 10 minutes at most)
    static readonly TimeSpan KeepPeriodsFor = TimeSpan.FromMinutes(11);

    readonly IRequestBreak _requestBreak;
    readonly IMessageBus _bus;
    readonly TimeProvider _time;
    readonly ILogger _logger;
    readonly object _sync = new();
    readonly List<AfkPeriod> _periods = [];
    ITimer? _timer;
    bool _on, _attempted, _breakSeen, _failed;

    public AfkService(IRequestBreak requestBreak, IMessageBus bus, TimeProvider time, ILogger<AfkService> logger)
    {
        _requestBreak = requestBreak;
        _bus = bus;
        _time = time;
        _logger = logger;
    }

    /// <summary>AFK is on.</summary>
    public bool On
    {
        get
        {
            lock (_sync) return _on;
        }
    }

    /// <summary>When AFK was turned on and off, recent ones only, oldest first.</summary>
    public IReadOnlyList<AfkPeriod> Periods
    {
        get
        {
            lock (_sync) return _periods.ToList();
        }
    }

    public AfkState GetState()
    {
        lock (_sync) return new AfkState(_on, _periods.ToList());
    }

    /// <summary>Starts following Request Break: turning it off in vatSys's Tools menu ends AFK.</summary>
    public void Start() => _timer ??= _time.CreateTimer(_ => Tick(), null, TickInterval, TickInterval);

    public void Set(bool on)
    {
        bool changed;
        lock (_sync) changed = SetLocked(on);
        if (changed) _bus.Publish(new AfkChanged(on));
    }

    // Call under _sync. False if it was already so.
    bool SetLocked(bool on)
    {
        if (_on == on) return false;
        _on = on;
        var now = _time.GetUtcNow().UtcDateTime;
        if (on) _periods.Add(new AfkPeriod(now, null));
        else if (_periods.Count > 0 && _periods[^1].EndUtc is null) _periods[^1] = _periods[^1] with { EndUtc = now };
        _periods.RemoveAll(p => p.EndUtc.HasValue && now - p.EndUtc.Value > KeepPeriodsFor);

        _attempted = _breakSeen = false;
        if (on) FollowRequestBreak();
        else if (_requestBreak.Available && _requestBreak.On) SetBreak(false);
        return true;
    }

    void Tick()
    {
        bool endedByController;
        lock (_sync)
        {
            if (_failed || !_on) return;
            try
            {
                endedByController = FollowRequestBreak();
            }
            catch (Exception ex)
            {
                // IRequestBreak tells the controller if Request Break fails
                _failed = true;
                _logger.LogError(ex, "AFK stopped following Request Break");
                return;
            }
        }

        if (endedByController) _bus.Publish(new AfkChanged(false));
    }

    // Call under _sync, while AFK is on: keeps Request Break in step with it. True if the controller turned Request Break
    // off, which ended AFK.
    bool FollowRequestBreak()
    {
        if (!_requestBreak.Available)
        {
            // Not connected (or not as ATC): request the break once they are
            _attempted = _breakSeen = false;
            return false;
        }

        if (_requestBreak.On)
        {
            _breakSeen = true;
            return false;
        }

        // It was on and they turned it off in Tools: that ends AFK
        if (_breakSeen) return SetLocked(false);

        if (!_attempted)
        {
            // Once per connection, so it never keeps clicking if vatSys won't
            _attempted = true;
            SetBreak(true);
            if (_requestBreak.On) _breakSeen = true;
        }

        return false;
    }

    // AFK only reads Request Break again once it is set, so it waits for it
    void SetBreak(bool on) => _requestBreak.Set(on, CancellationToken.None).GetAwaiter().GetResult();

    public void Dispose() => _timer?.Dispose();
}
