namespace VSCSExtension.Core.Playback;

/// <summary>
/// Recording and replay: the SAY AGAIN key, PLAY BACK, and the replay keybinds. No audio, callsigns or anything about
/// transmissions is ever stored here.
/// </summary>
/// <remarks>
/// The extension keeps them in the <c>Playback</c> section of VSCSExtension.json. The UI changes them through
/// <see cref="PlaybackService.UpdateSettings"/>, which calls <see cref="Normalise"/>.
/// </remarks>
public sealed class PlaybackSettings
{
    /// <summary>vatSys-format InputMap JSON for the Replay Last key, or empty. Set in vatSys's Keyboard window.</summary>
    public string ReplayBinding { get; set; } = "";

    /// <summary>vatSys-format InputMap JSON for the Replay Coord key, or empty. Set in vatSys's Keyboard window.</summary>
    public string CoordReplayBinding { get; set; } = "";

    /// <summary>How long transmissions are kept: 1-5 minutes.</summary>
    public int RetentionMinutes { get; set; } = 5;

    /// <summary>How long line calls are kept: 1-10 minutes.</summary>
    public int CoordRetentionMinutes { get; set; } = 10;

    /// <summary>Stop a replay as soon as a transmission is received, or someone speaks on a line.</summary>
    public bool StopOnNewAudio { get; set; } = true;

    /// <summary>Highlight the selected aircraft's transmissions in the PLAY BACK list.</summary>
    public bool HighlightSelectedPilot { get; set; } = true;

    /// <summary>Replay volume, 0-200 percent, on top of the vatSys output volume.</summary>
    public int VolumePercent { get; set; } = 100;

    /// <summary>Replay speed, 100-200 percent, pitch unchanged.</summary>
    public int SpeedPercent { get; set; } = 100;

    /// <summary>Brings every value into its range.</summary>
    public void Normalise()
    {
        RetentionMinutes = Math.Max(1, Math.Min(5, RetentionMinutes));
        CoordRetentionMinutes = Math.Max(1, Math.Min(10, CoordRetentionMinutes));
        VolumePercent = Math.Max(0, Math.Min(200, VolumePercent));
        SpeedPercent = Math.Max(100, Math.Min(200, SpeedPercent));
        ReplayBinding ??= "";
        CoordReplayBinding ??= "";
    }

    /// <summary>A copy, so a change can be checked before it is applied.</summary>
    public PlaybackSettings Clone() => (PlaybackSettings)MemberwiseClone();
}
