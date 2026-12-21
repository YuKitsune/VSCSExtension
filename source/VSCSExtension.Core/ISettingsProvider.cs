namespace VSCSExtension.Core;

/// <summary>
/// Where a feature's settings are kept: its section of the extension's settings file.
/// </summary>
/// <typeparam name="T">The feature's settings.</typeparam>
public interface ISettingsProvider<T> where T : class
{
    /// <summary>The saved settings.</summary>
    T Load();

    /// <summary>Saves the settings after a change. Never throws: it tells the controller if they cannot be saved.</summary>
    void Save(T settings);
}
