using VSCSExtension.Core;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Playback;

namespace VSCSExtension;

/// <summary>
/// Gives each feature its own section of <see cref="ExtensionSettings"/>, and saves the file when one changes.
/// </summary>
sealed class FeatureSettings(ExtensionSettings settings) :
    ISettingsProvider<PlaybackSettings>,
    ISettingsProvider<AlertSettings>,
    ISettingsProvider<EffectsSettings>
{
    PlaybackSettings ISettingsProvider<PlaybackSettings>.Load() => settings.Playback;

    void ISettingsProvider<PlaybackSettings>.Save(PlaybackSettings changed) => settings.Save(s => s.Playback = changed);

    AlertSettings ISettingsProvider<AlertSettings>.Load() => settings.Alerts;

    void ISettingsProvider<AlertSettings>.Save(AlertSettings changed) => settings.Save(s => s.Alerts = changed);

    EffectsSettings ISettingsProvider<EffectsSettings>.Load() => settings.Effects;

    void ISettingsProvider<EffectsSettings>.Save(EffectsSettings changed) => settings.Save(s => s.Effects = changed);
}
