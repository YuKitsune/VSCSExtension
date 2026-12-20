namespace VSCSExtension.Core.SayAgain;

/// <summary>
/// Say Again's preferences. No audio, callsigns or anything about transmissions is ever stored here.
/// </summary>
/// <remarks>
/// The extension keeps them in the <c>SayAgain</c> section of VSCSExtension.json. The web UI reads and changes them
/// through <see cref="SayAgainService"/>, which calls <see cref="Normalise"/> on every change.
/// </remarks>
public sealed class SayAgainSettings
{
    /// <summary>vatSys-format InputMap JSON for the Replay Last key, or empty. Set in vatSys's Keyboard window.</summary>
    public string ReplayBinding { get; set; } = "";

    /// <summary>vatSys-format InputMap JSON for the Replay Coord key, or empty. Set in vatSys's Keyboard window.</summary>
    public string CoordReplayBinding { get; set; } = "";

    /// <summary>Frequency calls: 1-5 minutes.</summary>
    public int RetentionMinutes { get; set; } = 5;

    /// <summary>Hotline/coldline calls: 1-10 minutes.</summary>
    public int CoordRetentionMinutes { get; set; } = 10;

    /// <summary>Stop a replay as soon as a new call comes in.</summary>
    public bool StopOnNewCall { get; set; } = true;

    /// <summary>Highlight the selected aircraft's calls in the PLAY BACK list.</summary>
    public bool HighlightSelectedPilot { get; set; } = true;

    /// <summary>Replay volume, 0-200 percent, on top of the vatSys output volume.</summary>
    public int VolumePercent { get; set; } = 100;

    /// <summary>Replay speed, 100-200 percent, pitch unchanged.</summary>
    public int SpeedPercent { get; set; } = 100;

    /// <summary>Pause other apps' media (Spotify, browser, etc.) while the radio is busy. Off by default.</summary>
    public bool PauseMedia { get; set; }

    /// <summary>Seconds of quiet before paused media resumes: 1-5, or <see cref="ResumeNever"/>.</summary>
    public int MediaResumeSeconds { get; set; } = 2;

    /// <summary><see cref="MediaResumeSeconds"/> value for "never resume".</summary>
    public const int ResumeNever = 6;

    /// <summary>The resume delay, or null for never.</summary>
    public TimeSpan? MediaResumeDelay() =>
        MediaResumeSeconds >= ResumeNever ? null : TimeSpan.FromSeconds(MediaResumeSeconds);

    /// <summary>Lower Discord's volume while the radio is busy (the same as Pause Media). Off by default.</summary>
    public bool DuckDiscord { get; set; }

    /// <summary>How much to lower Discord by: 10-100 percent, in tens (100 = silent).</summary>
    public int DuckPercent { get; set; } = 50;

    /// <summary>Handoff Alert: tones for a handoff to you, your handoff accepted, and your handoff refused. Off by default.</summary>
    public bool HandoffAlert { get; set; }

    /// <summary>Seconds between repeats while a handoff to you waits: 3-10, or <see cref="RepeatOff"/>.</summary>
    public int HandoffRepeatSeconds { get; set; } = 5;

    /// <summary><see cref="HandoffRepeatSeconds"/> value for "don't repeat".</summary>
    public const int RepeatOff = 2;

    /// <summary>The repeat interval, or null for no repeat.</summary>
    public TimeSpan? HandoffRepeat() =>
        HandoffRepeatSeconds <= RepeatOff ? null : TimeSpan.FromSeconds(HandoffRepeatSeconds);

    /// <summary>Alert volume (handoff and Blocked tones), 0-100 percent of the vatSys alert volume.</summary>
    public int HandoffVolumePercent { get; set; } = 100;

    /// <summary>
    /// Blocked: catch a station calling on your frequency while you transmit (Audio for VATSIM otherwise drops it
    /// unheard) and keep the call for replay. On by default. Off leaves Audio for VATSIM untouched, and with it
    /// <see cref="OverYouUi"/> and <see cref="OverYouTone"/>.
    /// </summary>
    public bool OverYouAlert { get; set; } = true;

    /// <summary>Blocked UI: BLOCKED on the SAY AGAIN key and the blocked frequency flashing red. On by default.</summary>
    public bool OverYouUi { get; set; } = true;

    /// <summary>Blocked Tone: a tone when you're blocked. Off by default.</summary>
    public bool OverYouTone { get; set; }

    /// <summary>
    /// Tone timing: true = as soon as you're blocked (while still transmitting), false = when you release PTT. During by
    /// default. Only applies while <see cref="OverYouTone"/> is on.
    /// </summary>
    public bool OverYouToneDuring { get; set; } = true;

    /// <summary>Brings every value into its range.</summary>
    public void Normalise()
    {
        RetentionMinutes = Math.Max(1, Math.Min(5, RetentionMinutes));
        CoordRetentionMinutes = Math.Max(1, Math.Min(10, CoordRetentionMinutes));
        VolumePercent = Math.Max(0, Math.Min(200, VolumePercent));
        SpeedPercent = Math.Max(100, Math.Min(200, SpeedPercent));
        MediaResumeSeconds = Math.Max(1, Math.Min(ResumeNever, MediaResumeSeconds));
        HandoffVolumePercent = Math.Max(0, Math.Min(100, HandoffVolumePercent));
        HandoffRepeatSeconds = Math.Max(RepeatOff, Math.Min(10, HandoffRepeatSeconds));
        DuckPercent = Math.Max(10, Math.Min(100, (int)Math.Round(DuckPercent / 10.0, MidpointRounding.AwayFromZero) * 10));
        ReplayBinding ??= "";
        CoordReplayBinding ??= "";
    }

    /// <summary>A copy, so a change can be checked before it is applied.</summary>
    public SayAgainSettings Clone() => (SayAgainSettings)MemberwiseClone();
}
