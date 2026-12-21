using Microsoft.Extensions.Logging;

namespace VSCSExtension.Core.Afk;

/// <summary>
/// The AFK key: away from the keyboard. Keeps the controller's Request Break (<see cref="IRequestBreak"/>) in step with it,
/// and tells PLAY BACK (<see cref="Changed"/>) so that it keeps the calls made while away.
/// </summary>
/// <remarks>Thread-safe: the UIs' commands arrive on the web server's threads.</remarks>
public sealed class AfkService : IDisposable
{
    static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(200);

    readonly AfkMode _mode;
    readonly ILogger _logger;
    readonly object _sync = new();
    Timer? _timer;
    bool _failed;

    public AfkService(IRequestBreak requestBreak, ILogger<AfkService> logger, Func<DateTime>? clock = null)
    {
        _logger = logger;
        _mode = new AfkMode(
            canRequestBreak: () => requestBreak.Available,
            breakOn: () => requestBreak.On,
            // AFK only reads Request Break again once it is set, so it waits for it
            setBreak: on => requestBreak.Set(on, CancellationToken.None).GetAwaiter().GetResult(),
            clock);
        _mode.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>AFK is on. Always off when vatSys starts.</summary>
    public bool On
    {
        get
        {
            lock (_sync) return _mode.On;
        }
    }

    /// <summary>When AFK was turned on and off, recent ones only, oldest first.</summary>
    public IReadOnlyList<AfkPeriod> Periods => _mode.Periods;

    public AfkState GetState() => new(On, Periods);

    /// <summary>Raised when AFK turns on or off. Can be raised on any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Starts following Request Break: turning it off in vatSys's Tools menu ends AFK.</summary>
    public void Start() => _timer ??= new Timer(_ => Tick(), null, TickInterval, TickInterval);

    public void Set(bool on)
    {
        lock (_sync) _mode.Set(on);
    }

    void Tick()
    {
        lock (_sync)
        {
            if (_failed || !_mode.On) return;
            try
            {
                _mode.Tick();
            }
            catch (Exception ex)
            {
                _failed = true;
                // IRequestBreak tells the controller if Request Break fails
                _logger.LogError(ex, "AFK stopped following Request Break");
            }
        }
    }

    public void Dispose() => _timer?.Dispose();
}
