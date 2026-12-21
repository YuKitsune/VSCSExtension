namespace VSCSExtension.Core.Alerts;

/// <summary>
/// "Blocked": someone transmitted on your frequency while you were transmitting, so neither of you heard
/// the other. Shown on the VSCS from the moment it's caught until <see cref="ShowFor"/> after you
/// release PTT. Tracks when a release follows a block, for a tone at release (Tone Timing: After).
/// Thread-safe: reports come from the message bus's loop, PTT from vatSys.
/// </summary>
public sealed class BlockedAlert
{
    public static readonly TimeSpan ShowFor = TimeSpan.FromSeconds(6);

    private readonly object sync = new object();
    private string? callsign, where;
    private DateTime? showUntilUtc;
    private bool pendingTone;

    /// <summary>
    /// A station blocked your transmission. Returns true if you had already released PTT when the report
    /// arrived (so a tone due at release must play now; otherwise <see cref="TransmitEnded"/> says when).
    /// </summary>
    public bool Report(string callsign, string where, bool stillTransmitting, DateTime nowUtc)
    {
        lock (sync)
        {
            this.callsign = callsign;
            this.where = where;
            if (stillTransmitting)
            {
                showUntilUtc = DateTime.MaxValue;
                pendingTone = true;
                return false;
            }
            showUntilUtc = nowUtc + ShowFor;
            pendingTone = false;
            return true;
        }
    }

    /// <summary>You released PTT. Returns true if a transmission was received over yours.</summary>
    public bool TransmitEnded(DateTime nowUtc)
    {
        lock (sync)
        {
            if (!pendingTone) return false;
            pendingTone = false;
            showUntilUtc = nowUtc + ShowFor;
            return true;
        }
    }

    /// <summary>Who blocked you and where, while it should be shown; otherwise null.</summary>
    public (string Callsign, string Where)? Current(DateTime nowUtc)
    {
        lock (sync)
        {
            if (showUntilUtc == null || nowUtc >= showUntilUtc.Value) return null;
            return (callsign ?? "?", where ?? "");
        }
    }

    /// <summary>Forgets it (disconnect).</summary>
    public void Reset()
    {
        lock (sync)
        {
            showUntilUtc = null;
            pendingTone = false;
            callsign = where = null;
        }
    }
}
