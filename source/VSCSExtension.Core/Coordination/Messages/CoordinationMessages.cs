namespace VSCSExtension.Core.Coordination.Messages;

/// <summary>A hotline or coldline has connected while none was. Followed by <see cref="LineCallEnded"/>.</summary>
public sealed record LineCallStarted;

/// <summary>No hotline or coldline is connected any more.</summary>
public sealed record LineCallEnded;

/// <summary>
/// The lines of every provider, after any line was added or removed, or changed state or details.
/// </summary>
public sealed record LinesChanged(IReadOnlyList<CoordinationLine> Lines);

/// <summary>The <see cref="CoordinationSettings"/> changed.</summary>
public sealed record CoordinationSettingsChanged(CoordinationSettings Settings);

/// <summary>The controller called a line, so the call it makes counts as outgoing.</summary>
public sealed record LineDialled(LineKey Line);

/// <summary>The call history changed. The calls, newest first.</summary>
public sealed record CallHistoryChanged(IReadOnlyList<CallRecord> Calls);

/// <summary>
/// A provider's lines changed: one was added or removed, or changed state or details. Published by the provider;
/// Coordination puts every provider's lines together and publishes <see cref="LinesChanged"/>.
/// </summary>
/// <param name="ProviderId">The provider's ID.</param>
public sealed record ProviderLinesChanged(string ProviderId);
