namespace VSCSExtension.Core.Atis;

/// <summary>
/// The ATISes on the air, and the one ATIS monitor that listens to them: a receive-only radio on an ATIS's frequency, at
/// its aerodrome. In vatSys, the monitor is the one its VSCS's Monitor ATIS key uses.
/// </summary>
/// <remarks>
/// A provider publishes <see cref="Messages.AtisStateChanged"/> when the ATISes on the air or the monitor may have changed,
/// from any thread. The methods can be called on any thread, so a provider must switch to the thread its system needs.
/// </remarks>
public interface IAtisProvider
{
    /// <summary>The voice ATISes on the air, and the frequency the monitor listens to.</summary>
    Task<AtisState> GetState(CancellationToken cancellationToken);

    /// <summary>Points the monitor at the station, and listens. Whatever it received before is no longer heard.</summary>
    Task Listen(AtisStation station, CancellationToken cancellationToken);

    /// <summary>Stops listening, and leaves the monitor as the system would have it.</summary>
    Task StopListening(CancellationToken cancellationToken);
}
