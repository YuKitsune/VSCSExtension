namespace VSCSExtension.Core.Afk;

/// <summary>One time away: when AFK was turned on, and off (null while it's still on).</summary>
public readonly record struct AfkPeriod(DateTime StartUtc, DateTime? EndUtc);

/// <summary>AFK, as the UI shows it.</summary>
/// <param name="On">AFK is on.</param>
/// <param name="Periods">The recent times away, oldest first. PLAY BACK marks them in its list.</param>
public sealed record AfkState(bool On, IReadOnlyList<AfkPeriod> Periods);

/// <summary>AFK was turned on or off.</summary>
public sealed record AfkChanged(bool On);
