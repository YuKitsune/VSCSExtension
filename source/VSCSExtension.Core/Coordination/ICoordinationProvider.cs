using VSCSExtension.Core.Coordination.Messages;

namespace VSCSExtension.Core.Coordination;

/// <summary>
/// A source of coordination lines, and the system that places the calls on them.
/// </summary>
/// <remarks>
/// <para>
/// A provider publishes <see cref="ProviderLinesChanged"/>, from any thread. The methods can be called on any thread, so a
/// provider must switch to the thread its system needs.
/// </para>
/// </remarks>
public interface ICoordinationProvider
{
    /// <summary>
    /// The provider's ID. Unique among the providers, and stable, because the UI addresses lines with it.
    /// </summary>
    string Id { get; }

    /// <summary>
    /// The provider's lines now. Each <see cref="CoordinationLine.Key"/> has this provider's <see cref="Id"/>.
    /// </summary>
    IReadOnlyList<CoordinationLine> GetLines();

    /// <summary>Calls the other end of an idle line.</summary>
    Task Call(string lineId, CancellationToken cancellationToken);

    /// <summary>Answers an incoming call on a line.</summary>
    Task Answer(string lineId, CancellationToken cancellationToken);

    /// <summary>
    /// Ends the call on a line, or stops calling. Also rejects an incoming call, ringing or (a hotline) connected: the
    /// caller's line closes at once.
    /// </summary>
    Task HangUp(string lineId, CancellationToken cancellationToken);
}
