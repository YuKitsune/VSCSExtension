using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Remote.Messages;

namespace VSCSExtension.Core.Remote;

/// <summary>
/// Keeps the <see cref="UiPreferences"/>, so every UI, in the vatSys window or on another device, has them. Publishes
/// <see cref="UiPreferencesChanged"/>. Thread-safe.
/// </summary>
public sealed class UiPreferenceStore(ISettingsProvider<UiPreferences> store, IMessageBus bus)
{
    readonly object _sync = new();
    UiPreferences _preferences = store.Load().Clone();

    /// <summary>The preferences now.</summary>
    public UiPreferences GetPreferences()
    {
        lock (_sync)
        {
            return _preferences.Clone();
        }
    }

    /// <summary>Replaces and saves the preferences, and publishes them. Returns them as kept.</summary>
    public UiPreferences UpdatePreferences(UiPreferences preferences)
    {
        var kept = preferences.Clone();
        lock (_sync)
        {
            _preferences = kept;
            // Under the lock, so the preferences are published in the order they changed
            bus.Publish(new UiPreferencesChanged(kept.Clone()));
        }

        store.Save(kept.Clone());
        return kept.Clone();
    }
}
