namespace VSCSExtension.Core.Session.Messages;

/// <summary>The controller has disconnected from the network. For privacy, nothing recorded survives it.</summary>
public sealed record NetworkDisconnected;

/// <summary>Audio for VATSIM has disconnected. For privacy, no transmission recorded survives it.</summary>
public sealed record AfvDisconnected;
