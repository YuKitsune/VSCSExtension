namespace VSCSExtension.Core.Audio;

/// <summary>
/// What happens to other apps' audio while the radio is busy, and the mains background noise on the controller's
/// transmissions. The extension keeps them in the <c>Effects</c> section of VSCSExtension.json.
/// </summary>
public sealed class EffectsSettings
{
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

    /// <summary>
    /// Mix a faint mains hum, as on a real console, into the controller's frequency transmissions. On by default.
    /// </summary>
    public bool MainsNoise { get; set; } = true;

    /// <summary>Brings every value into its range.</summary>
    public void Normalise()
    {
        MediaResumeSeconds = Math.Max(1, Math.Min(ResumeNever, MediaResumeSeconds));
        DuckPercent = Math.Max(10, Math.Min(100, (int)Math.Round(DuckPercent / 10.0, MidpointRounding.AwayFromZero) * 10));
    }

    /// <summary>A copy, so a change can be checked before it is applied.</summary>
    public EffectsSettings Clone() => (EffectsSettings)MemberwiseClone();
}
