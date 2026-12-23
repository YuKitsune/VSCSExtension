namespace VSCSExtension.Core.Afk;

/// <summary>One time away: when AFK was turned on, and off (null while it's still on).</summary>
public readonly record struct AfkPeriod(DateTime StartUtc, DateTime? EndUtc);

/// <summary>AFK: whether it is on, and the recent times away.</summary>
/// <param name="On">AFK is on.</param>
/// <param name="Periods">The recent times away, oldest first.</param>
public sealed record AfkState(bool On, IReadOnlyList<AfkPeriod> Periods);
