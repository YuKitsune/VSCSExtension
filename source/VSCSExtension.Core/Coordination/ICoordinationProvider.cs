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
/// <para>
/// A provider's calls follow the VSCS's rules, which its system may give it or it must make up itself:
/// </para>
/// <list type="bullet">
/// <item>Only one landline call (hotline or coldline) is connected at a time. A hotline that comes in while one is
/// connected is rejected at once; one that comes in while none is opens at once. Answering a call ends the
/// one that is connected, or being made. Unless <see cref="CoordinationSettings.CanHaveSimultaneousCalls"/>: then a
/// hotline that comes in during a call opens beside it, and answering keeps the other calls. A provider follows the
/// settings it is started with, and <see cref="CoordinationSettingsChanged"/>.</item>
/// <item>A coldline that rings in joins the call queue, after the calls already in it, whatever is connected
/// (<see cref="CoordinationLine.QueuePosition"/>). The queue has no limit.</item>
/// <item>A line whose call the other end rejected is <see cref="CoordinationLine.Busy"/> for a few seconds.</item>
/// </list>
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

    /// <summary>Ends the call on a line, or stops calling. Also rejects an incoming call.</summary>
    Task HangUp(string lineId, CancellationToken cancellationToken);
}
