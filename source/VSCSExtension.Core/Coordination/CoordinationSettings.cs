namespace VSCSExtension.Core.Coordination;

/// <summary>
/// How line calls are taken. The extension keeps them in the <c>Coordination</c> section of VSCSExtension.json.
/// </summary>
public sealed class CoordinationSettings
{
    /// <summary>
    /// More than one line call can be on at once: a hotline that comes in during a call opens beside it, and answering a
    /// call keeps the others. Off by default: one call at a time, as on the VSCS (<see cref="ICoordinationProvider"/>).
    /// </summary>
    public bool CanHaveSimultaneousCalls { get; set; }

    /// <summary>A copy, so the settings handed out cannot be changed under the service.</summary>
    public CoordinationSettings Clone() => (CoordinationSettings)MemberwiseClone();
}
