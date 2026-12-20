namespace VSCSExtension.Core.Coordination;

/// <summary>
/// A source of coordination lines, and the system that places the calls on them.
/// </summary>
/// <remarks>
/// <para>
/// A provider can raise <see cref="LinesChanged"/> on any thread. The methods can be called on any thread, so a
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

    /// <summary>
    /// Raised when a line is added or removed, or when a line's state or details change.
    /// </summary>
    event EventHandler? LinesChanged;

    /// <summary>Calls the other end of an idle line.</summary>
    Task Call(string lineId, CancellationToken cancellationToken);

    /// <summary>Answers an incoming call on a line.</summary>
    Task Answer(string lineId, CancellationToken cancellationToken);

    /// <summary>Ends the call on a line, or stops calling. Also rejects an incoming call.</summary>
    Task HangUp(string lineId, CancellationToken cancellationToken);
}
