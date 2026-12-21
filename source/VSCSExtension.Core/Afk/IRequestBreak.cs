namespace VSCSExtension.Core.Afk;

/// <summary>
/// The controller's Request Break, which AFK turns on while they are away, and which ends AFK when they turn it off.
/// </summary>
public interface IRequestBreak
{
    /// <summary>
    /// A break can be requested now: connected as a controller, with a vatSys that supports it. Can be read on any
    /// thread.
    /// </summary>
    bool Available { get; }

    /// <summary>Request Break is on. False while it is not <see cref="Available"/>. Can be read on any thread.</summary>
    bool On { get; }

    /// <summary>Turns Request Break on or off. Does nothing while it is not <see cref="Available"/>.</summary>
    Task Set(bool on, CancellationToken cancellationToken);
}
