namespace VSCSExtension.Core.Alerts;

/// <summary>
/// "Blocked": someone transmitted on your frequency while you were transmitting, so neither of you heard
/// the other. Reported from the moment it's caught until <see cref="ReportFor"/> after your transmission
/// ends. Tracks when the end of a transmission follows a block, for a tone then (Tone Timing: After).
/// Thread-safe: reports come from the message bus's loop, the end of a transmission from vatSys.
/// </summary>
public sealed class BlockedAlert
{
    public static readonly TimeSpan ReportFor = TimeSpan.FromSeconds(6);

    readonly object sync = new object();
    string? callsign, where;
    DateTime? reportUntilUtc;
    bool pendingTone;

    /// <summary>
    /// A station blocked your transmission. Returns true if your transmission had already ended when the report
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
                reportUntilUtc = DateTime.MaxValue;
                pendingTone = true;
                return false;
            }
            reportUntilUtc = nowUtc + ReportFor;
            pendingTone = false;
            return true;
        }
    }

    /// <summary>Your transmission ended. Returns true if a transmission was received over yours.</summary>
    public bool TransmitEnded(DateTime nowUtc)
    {
        lock (sync)
        {
            if (!pendingTone)
            {
                return false;
            }

            pendingTone = false;
            reportUntilUtc = nowUtc + ReportFor;
            return true;
        }
    }

    /// <summary>Who blocked you and where, while it is reported; otherwise null.</summary>
    public (string Callsign, string Where)? Current(DateTime nowUtc)
    {
        lock (sync)
        {
            if (reportUntilUtc == null || nowUtc >= reportUntilUtc.Value)
            {
                return null;
            }

            return (callsign ?? "?", where ?? "");
        }
    }

    /// <summary>Forgets it (disconnect).</summary>
    public void Reset()
    {
        lock (sync)
        {
            reportUntilUtc = null;
            pendingTone = false;
            callsign = where = null;
        }
    }
}
