namespace VSCSExtension.Core.SayAgain;

/// <summary>
/// Say Again, as the web UI uses it: replay of recent frequency and line calls (the SAY AGAIN key and the PLAY BACK
/// page), AFK, and Say Again's settings.
/// </summary>
/// <remarks>
/// Every member can be called from any thread. The events can be raised on any thread. No audio leaves the extension:
/// the UI gets the list of calls and tells the extension which one to play.
/// </remarks>
public interface ISayAgain
{
    /// <summary>The state, the list, and the settings, for a UI that has just connected.</summary>
    SayAgainSnapshot GetSnapshot();

    SayAgainState GetState();

    /// <summary>The PLAY BACK list, newest first.</summary>
    IReadOnlyList<SayAgainRow> GetCalls();

    SayAgainSettings GetSettings();

    /// <summary>
    /// Applies and saves new settings. Values out of range are brought into range. The replay keybinds are set in
    /// vatSys's Keyboard window, so the ones given here are ignored. Returns the settings as applied.
    /// </summary>
    SayAgainSettings UpdateSettings(SayAgainSettings settings);

    /// <summary>
    /// The SAY AGAIN key: plays the newest call from someone else on a frequency. Pressed again, it pauses; again, it
    /// carries on. Once a replay has finished, a press plays the newest call again (a newer one if one came in).
    /// </summary>
    void PressSayAgain();

    /// <summary>
    /// PLAY BACK's Play/Pause: pauses or carries on, or plays <paramref name="callId"/> (else the last call played, else
    /// the newest). A different call picked while one plays plays that one instead.
    /// </summary>
    void PlayPause(long? callId);

    /// <summary>As <see cref="PlayPause"/>, but each call carries on into the next newer one.</summary>
    void PlayContinuous(long? callId);

    /// <summary>Plays the call older than the one playing (or than <paramref name="callId"/>).</summary>
    void Previous(long? callId);

    /// <summary>Plays the call newer than the one playing (or than <paramref name="callId"/>).</summary>
    void Next(long? callId);

    /// <summary>Stops any replay, frequency or line, and continuous play.</summary>
    void Stop();

    /// <summary>Moves the replay by <paramref name="seconds"/> of what is heard: negative rewinds, positive goes forward.</summary>
    void Skip(double seconds);

    /// <summary>
    /// Turns AFK on or off. While AFK is on, calls are kept until the usual time after AFK goes off, and vatSys's
    /// Request Break is on.
    /// </summary>
    Task SetAfk(bool on);

    /// <summary>Clears BLOCKED from the SAY AGAIN key.</summary>
    void DismissBlocked();

    /// <summary>PLAY BACK's DELETE ALL: stops any replay, and deletes every call kept, frequency and line.</summary>
    void DeleteAll();

    /// <summary>
    /// Raised regularly, about five times a second, and when something changes. <see cref="GetState"/> may or may not
    /// return something new: compare it with the last one sent.
    /// </summary>
    event EventHandler? StateChanged;

    /// <summary>The PLAY BACK list has changed.</summary>
    event EventHandler? CallsChanged;

    /// <summary>The settings have changed (from a UI, or from vatSys's Keyboard window).</summary>
    event EventHandler? SettingsChanged;
}
