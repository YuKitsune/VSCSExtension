namespace VSCSExtension.Core.Coordination.Messages;

/// <summary>A hotline or coldline has connected while none was. Followed by <see cref="LineCallEnded"/>.</summary>
public sealed record LineCallStarted;

/// <summary>No hotline or coldline is connected any more.</summary>
public sealed record LineCallEnded;
