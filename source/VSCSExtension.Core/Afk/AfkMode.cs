namespace VSCSExtension.Core.Afk;

/// <summary>
/// AFK, the AFK key:
/// <list type="bullet">
/// <item>Calls and coord made while AFK is on are kept until the usual keep time after AFK is turned off (PLAY BACK
/// follows <see cref="Changed"/>). Calls from before expire as normal; disconnecting still wipes everything.</item>
/// <item>Turns on vatSys's Request Break (Tools menu), as soon as you're connected as ATC if you aren't yet.
/// Turning AFK off turns Request Break off.</item>
/// <item>Turning Request Break off yourself (in Tools) turns AFK off too.</item>
/// </list>
/// Always off when vatSys starts.
/// </summary>
public sealed class AfkMode
{
    // Markers older than this can't have calls left next to them (line calls are kept 10 minutes at most)
    private static readonly TimeSpan KeepPeriodsFor = TimeSpan.FromMinutes(11);

    private readonly Func<bool> canRequestBreak;
    private readonly Func<bool> breakOn;
    private readonly Action<bool> setBreak;
    private bool attempted, breakSeen;
    private readonly object sync = new object();
    private readonly List<AfkPeriod> periods = new List<AfkPeriod>();
    private readonly Func<DateTime> clock;

    /// <param name="canRequestBreak">Connected as ATC (vatSys only sends a break request then).</param>
    /// <param name="breakOn">vatSys's Request Break is on.</param>
    /// <param name="setBreak">Turns vatSys's Request Break on or off, before it returns.</param>
    public AfkMode(Func<bool> canRequestBreak, Func<bool> breakOn, Action<bool> setBreak, Func<DateTime>? clock = null)
    {
        this.clock = clock ?? (() => DateTime.UtcNow);
        this.canRequestBreak = canRequestBreak;
        this.breakOn = breakOn;
        this.setBreak = setBreak;
    }

    public bool On { get; private set; }

    public event EventHandler? Changed;

    public void Toggle() => Set(!On);

    public void Set(bool on)
    {
        if (On == on) return;
        On = on;
        var now = clock();
        lock (sync)
        {
            if (on) periods.Add(new AfkPeriod(now, null));
            else if (periods.Count > 0 && periods[periods.Count - 1].EndUtc == null)
                periods[periods.Count - 1] = new AfkPeriod(periods[periods.Count - 1].StartUtc, now);
            periods.RemoveAll(p => p.EndUtc.HasValue && now - p.EndUtc.Value > KeepPeriodsFor);
        }
        attempted = breakSeen = false;
        if (on) Tick();
        else if (canRequestBreak() && breakOn()) setBreak(false);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>When AFK was turned on and off (recent ones only), for the markers in the PLAY BACK list.</summary>
    public IReadOnlyList<AfkPeriod> Periods { get { lock (sync) return periods.ToList(); } }


    /// <summary>Keeps Request Break in step with AFK. Call regularly on vatSys's UI thread.</summary>
    public void Tick()
    {
        if (!On) return;
        if (!canRequestBreak())
        {
            // Not connected (or not as ATC): request the break once you are.
            attempted = breakSeen = false;
            return;
        }
        if (breakOn()) { breakSeen = true; return; }
        if (breakSeen)
        {
            // It was on and you turned it off in Tools: that ends AFK.
            Set(false);
            return;
        }
        if (!attempted)
        {
            attempted = true; // once per connection, so it never keeps clicking if vatSys won't
            setBreak(true);
            if (breakOn()) breakSeen = true;
        }
    }
}

/// <summary>One time away: when AFK was turned on, and off (null while it's still on).</summary>
public readonly record struct AfkPeriod(DateTime StartUtc, DateTime? EndUtc);

/// <summary>AFK, as the UI shows it.</summary>
/// <param name="On">AFK is on.</param>
/// <param name="Periods">The recent times away, oldest first. PLAY BACK marks them in its list.</param>
public sealed record AfkState(bool On, IReadOnlyList<AfkPeriod> Periods);
