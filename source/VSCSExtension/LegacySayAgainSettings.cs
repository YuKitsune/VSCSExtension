using System.IO;
using System.Xml.Serialization;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Playback;

namespace VSCSExtension;

/// <summary>
/// The settings as they were kept before recording, the alerts and the effects had their own sections: the old
/// <c>SayAgain</c> section of VSCSExtension.json, and the standalone Say Again plugin's settings.xml, which has the same
/// names. Only read, to move them into <see cref="ExtensionSettings.Playback"/>, <see cref="ExtensionSettings.Alerts"/>
/// and <see cref="ExtensionSettings.Effects"/>. Names that either no longer has are ignored.
/// </summary>
/// <remarks>Public, because <see cref="XmlSerializer"/> only reads public types.</remarks>
public sealed class LegacySayAgainSettings
{
    public string ReplayBinding { get; set; } = "";
    public string CoordReplayBinding { get; set; } = "";
    public int RetentionMinutes { get; set; } = 5;
    public int CoordRetentionMinutes { get; set; } = 10;
    public bool StopOnNewCall { get; set; } = true;
    public bool HighlightSelectedPilot { get; set; } = true;
    public int VolumePercent { get; set; } = 100;
    public int SpeedPercent { get; set; } = 100;
    public bool PauseMedia { get; set; }
    public int MediaResumeSeconds { get; set; } = 2;
    public bool DuckDiscord { get; set; }
    public int DuckPercent { get; set; } = 50;
    public bool HandoffAlert { get; set; }
    public int HandoffRepeatSeconds { get; set; } = 5;
    public bool OverYouUi { get; set; } = true;
    public bool OverYouTone { get; set; }
    public bool OverYouToneDuring { get; set; } = true;

    /// <summary>Replaces the new sections of <paramref name="settings"/> with these.</summary>
    public void MoveTo(ExtensionSettings settings)
    {
        settings.Playback = new PlaybackSettings
        {
            ReplayBinding = ReplayBinding ?? "",
            CoordReplayBinding = CoordReplayBinding ?? "",
            RetentionMinutes = RetentionMinutes,
            CoordRetentionMinutes = CoordRetentionMinutes,
            StopOnNewCall = StopOnNewCall,
            HighlightSelectedPilot = HighlightSelectedPilot,
            VolumePercent = VolumePercent,
            SpeedPercent = SpeedPercent,
        };
        settings.Playback.Normalise();

        settings.Alerts = new AlertSettings
        {
            HandoffAlert = HandoffAlert,
            HandoffRepeatSeconds = HandoffRepeatSeconds,
            ShowBlocked = OverYouUi,
            BlockedTone = !OverYouTone ? BlockedTone.Off : OverYouToneDuring ? BlockedTone.During : BlockedTone.After,
        };
        settings.Alerts.Normalise();

        settings.Effects = new EffectsSettings
        {
            PauseMedia = PauseMedia,
            MediaResumeSeconds = MediaResumeSeconds,
            DuckDiscord = DuckDiscord,
            DuckPercent = DuckPercent,
        };
        settings.Effects.Normalise();
    }

    /// <summary>The standalone Say Again plugin's settings, if it was used on this computer; otherwise null.</summary>
    public static LegacySayAgainSettings? ImportFromStandalonePlugin()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AFVReplay", "settings.xml");
        if (!File.Exists(path)) return null;
        try
        {
            using var stream = File.OpenRead(path);
            var serializer = new XmlSerializer(typeof(LegacySayAgainSettings), new XmlRootAttribute("ReplaySettings"));
            return serializer.Deserialize(stream) as LegacySayAgainSettings;
        }
        catch
        {
            // Unreadable: start from the defaults
            return null;
        }
    }
}
