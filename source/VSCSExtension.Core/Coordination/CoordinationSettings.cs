namespace VSCSExtension.Core.Coordination;

/// <summary>
/// How line calls are taken. The extension keeps them in the <c>Coordination</c> section of VSCSExtension.json.
/// </summary>
public sealed class CoordinationSettings
{
    /// <summary>
    /// More than one line call can be on at once: a hotline that comes in during a call opens beside it, and answering a
    /// call keeps the others. On by default. Off: one call at a time (<see cref="ICoordinationProvider"/>).
    /// </summary>
    public bool CanHaveSimultaneousCalls { get; set; } = true;

    /// <summary>
    /// Besides a line to each controller, a line to each sector another controller has while the sector's own position
    /// is offline (<see cref="Messages.CoordinationLine.IsSectorLine"/>). Calling it calls that controller. Off by
    /// default.
    /// </summary>
    public bool ShouldIncludeSectorLines { get; set; }

    /// <summary>A copy, so the settings handed out cannot be changed under the service.</summary>
    public CoordinationSettings Clone() => (CoordinationSettings)MemberwiseClone();
}
