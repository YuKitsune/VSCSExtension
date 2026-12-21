using System.Globalization;
using VSCSExtension.Core.Afk;
using VSCSExtension.Core.Playback.Audio;

namespace VSCSExtension.Core.Playback;

/// <summary>A thin line in the PLAY BACK list: "Away from Keyboard 0402Z" or "Back at Keyboard 0431Z".</summary>
public sealed class AfkMarker : IEquatable<AfkMarker>
{
    public AfkMarker(bool away, DateTime atUtc) { Away = away; AtUtc = atUtc; }

    public bool Away { get; }
    public DateTime AtUtc { get; }

    public string Text => (Away ? "Away from Keyboard " : "Back at Keyboard ") + AtUtc.ToString("HHmm", CultureInfo.InvariantCulture) + "Z";

    public bool Equals(AfkMarker? other) => other != null && other.Away == Away && other.AtUtc == AtUtc;
    public override bool Equals(object? obj) => Equals(obj as AfkMarker);
    public override int GetHashCode() => AtUtc.GetHashCode() ^ (Away ? 1 : 0);

    /// <summary>
    /// The list's rows: the calls (newest first) with a marker where each time away started and ended.
    /// The newest period's markers stay visible at the list boundaries; older markers need calls on both sides.
    /// </summary>
    public static List<object> Place(IReadOnlyList<Clip> newestFirst, IEnumerable<AfkPeriod> periods)
    {
        var history = periods.ToList();
        AfkPeriod? latest = history.Count > 0 ? history[history.Count - 1] : (AfkPeriod?)null;
        var markers = new List<AfkMarker>();
        foreach (var p in history)
        {
            markers.Add(new AfkMarker(true, p.StartUtc));
            if (p.EndUtc.HasValue) markers.Add(new AfkMarker(false, p.EndUtc.Value));
        }
        // Newest first, like the calls; Back above Away for the same moment.
        markers = markers.OrderByDescending(m => m.AtUtc).ThenBy(m => m.Away).ToList();

        var rows = new List<object>(newestFirst.Count + markers.Count);
        int mi = 0;
        for (int i = 0; i <= newestFirst.Count; i++)
        {
            // Markers newer than this call go above it.
            while (mi < markers.Count && (i == newestFirst.Count || markers[mi].AtUtc > newestFirst[i].EndUtc))
            {
                var marker = markers[mi];
                bool latestPeriodMarker = latest.HasValue &&
                    (marker.Away && marker.AtUtc == latest.Value.StartUtc ||
                     !marker.Away && latest.Value.EndUtc == marker.AtUtc);
                if (latestPeriodMarker || i > 0 && i < newestFirst.Count) rows.Add(marker);
                mi++;
            }
            if (i < newestFirst.Count) rows.Add(newestFirst[i]);
        }
        return rows;
    }
}
