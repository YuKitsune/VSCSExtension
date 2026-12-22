using VSCSExtension.Core.Atis.Messages;

namespace VSCSExtension.Core.Atis;

/// <summary>
/// The ATISes on the air, and the one ATIS monitor that listens to them: a receive-only radio on an ATIS's frequency, at
/// its aerodrome. In vatSys, the monitor is the one its VSCS's Monitor ATIS key uses.
/// </summary>
/// <remarks>
/// A provider publishes <see cref="AtisStateChanged"/> when it starts, and whenever the ATISes on the air or what the
/// monitor receives change, from any thread. The methods can be called on any thread, so a provider must switch to the
/// thread its system needs.
/// </remarks>
public interface IAtisProvider
{
    /// <summary>Points the monitor at the station, and listens. Whatever it received before is no longer heard.</summary>
    Task Listen(AtisStation station, CancellationToken cancellationToken);

    /// <summary>Stops listening, and leaves the monitor as the system would have it.</summary>
    Task StopListening(CancellationToken cancellationToken);
}
