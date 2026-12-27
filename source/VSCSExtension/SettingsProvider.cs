using Microsoft.Extensions.Logging;
using VatSysExtensions.Core;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Remote;
using VSCSExtension.Core;

namespace VSCSExtension;

/// <summary>
/// Gives each feature its own section of <see cref="ExtensionSettings"/>, and saves the file when one changes.
/// </summary>
sealed class SettingsProvider(ExtensionSettings settings, ILogger<SettingsProvider> logger, IErrorWindow errorWindow) :
    ISettingsProvider<PlaybackSettings>,
    ISettingsProvider<AlertSettings>,
    ISettingsProvider<EffectsSettings>,
    ISettingsProvider<UiPreferences>,
    ISettingsProvider<CoordinationSettings>
{
    PlaybackSettings ISettingsProvider<PlaybackSettings>.Load() => settings.Playback;

    void ISettingsProvider<PlaybackSettings>.Save(PlaybackSettings changed) =>
        Save(s => s.Playback = changed, "The PLAY BACK settings could not be saved.");

    AlertSettings ISettingsProvider<AlertSettings>.Load() => settings.Alerts;

    void ISettingsProvider<AlertSettings>.Save(AlertSettings changed) =>
        Save(s => s.Alerts = changed, "The alert settings could not be saved.");

    EffectsSettings ISettingsProvider<EffectsSettings>.Load() => settings.Effects;

    void ISettingsProvider<EffectsSettings>.Save(EffectsSettings changed) =>
        Save(s => s.Effects = changed, "The effects settings could not be saved.");

    UiPreferences ISettingsProvider<UiPreferences>.Load() => settings.Ui;

    void ISettingsProvider<UiPreferences>.Save(UiPreferences changed) =>
        Save(s => s.Ui = changed, "The display preferences could not be saved.");

    CoordinationSettings ISettingsProvider<CoordinationSettings>.Load() => settings.Coordination;

    void ISettingsProvider<CoordinationSettings>.Save(CoordinationSettings changed) =>
        Save(s => s.Coordination = changed, "The call settings could not be saved.");

    // The change is kept while vatSys runs, even if the file cannot be written
    void Save(Action<ExtensionSettings> change, string failure)
    {
        try
        {
            settings.Save(change);
        }
        catch (Exception ex)
        {
            errorWindow.ShowError(logger, failure, ex);
        }
    }
}
