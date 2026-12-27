namespace VSCSExtension.Core.Remote.Messages;

/// <summary>The VSCS window went full screen, or came out of it.</summary>
public sealed record WindowFullscreenChanged(bool Fullscreen);

/// <summary>The VSCS window went into mini mode, or came out of it.</summary>
public sealed record WindowMiniChanged(bool Mini);

/// <summary>The VSCS window is now kept above other windows, or no longer.</summary>
public sealed record WindowAlwaysOnTopChanged(bool AlwaysOnTop);

/// <summary>A UI changed the <see cref="UiPreferences"/>.</summary>
public sealed record UiPreferencesChanged(UiPreferences Preferences);

/// <summary>Access from other devices was turned on (with a new access key) or off.</summary>
public sealed record RemoteAccessChanged(RemoteAccessInfo Info);
