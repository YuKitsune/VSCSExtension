using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using vatsys;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Remote;

namespace VSCSExtension;

/// <summary>
/// The extension's settings, in VSCSExtension.json in the vatSys Files folder.
/// </summary>
public sealed class ExtensionSettings
{
    /// <summary>The port of the UI's web server. VACS uses 9600, so this is different by default.</summary>
    public int Port { get; set; } = 9610;

    /// <summary>
    /// Serve the UI to other devices on the network, not only this computer. The UI turns it on (remote_access_enable).
    /// The server is vatSys's own, so vatSys's firewall rule covers it; nothing in Windows is changed.
    /// </summary>
    public bool AllowRemoteAccess { get; set; }

    /// <summary>
    /// The secret that other devices need to control the VSCS. The QR code's address carries it. Made new each time
    /// access from other devices is turned on, and deleted when it is turned off, which shuts out every device that had
    /// it.
    /// </summary>
    public string AccessKey { get; set; } = "";

    /// <summary>Open the VSCS window, and hide vatSys's own, when vatSys starts.</summary>
    public bool OpenOnStart { get; set; } = true;

    /// <summary>
    /// The scale of the UI in the vatSys window, where 1 is the size of the vacs client. The UI changes it, and resets it
    /// to the default (window_zoom). Browsers opened from other devices have their own zoom.
    /// </summary>
    public double Zoom { get; set; } = DefaultZoom;

    /// <summary>Keep the VSCS window above other windows.</summary>
    public bool AlwaysOnTop { get; set; }

    /// <summary>Smaller than the vacs client, so that the VSCS fits beside the radar on smaller screens.</summary>
    public const double DefaultZoom = 0.75;

    /// <summary>Recording and replay.</summary>
    public PlaybackSettings Playback { get; set; } = new();

    /// <summary>The extension's keybinds, set in vatSys's Keyboard window.</summary>
    public KeybindSettings Keybinds { get; set; } = new();

    /// <summary>The handoff and Blocked alerts.</summary>
    public AlertSettings Alerts { get; set; } = new();

    /// <summary>Pause Media and Duck Discord.</summary>
    public EffectsSettings Effects { get; set; } = new();

    /// <summary>The UI's own preferences, kept as it sends them.</summary>
    public UiPreferences Ui { get; set; } = new();

    /// <summary>How line calls are taken.</summary>
    public CoordinationSettings Coordination { get; set; } = new();

    /// <summary>
    /// Frequencies offered when adding a frequency, beside the stations of the position and the profile. They are no
    /// stations on the network: each is heard and transmitted on from the transceivers of the controller's own
    /// frequencies.
    /// </summary>
    public List<AdditionalFrequency> AdditionalFrequencies { get; set; } =
    [
        new() { Name = "GUARD", Frequency = 121.5m },
        new() { Name = "UNICOM", Frequency = 122.8m },
    ];

    // The features save from the web server's threads
    static readonly object SaveLock = new();

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        // Edited by hand: "additionalFrequencies" is AdditionalFrequencies
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FilePath => Path.Combine(Helpers.GetFilesFolder(), "VSCSExtension.json");

    /// <summary>
    /// Reads the settings. Writes the defaults to the file if there is none. Makes the access key if access from other
    /// devices is on without one (the key was deleted from the file, say).
    /// </summary>
    public static ExtensionSettings Load()
    {
        var settings = File.Exists(FilePath)
            ? JsonSerializer.Deserialize<ExtensionSettings>(File.ReadAllText(FilePath), JsonOptions)
            : null;
        var save = settings is null;
        settings ??= new ExtensionSettings();

        // A section set to null by hand goes back to its defaults
        settings.Playback ??= new PlaybackSettings();
        settings.Keybinds ??= new KeybindSettings();
        settings.Alerts ??= new AlertSettings();
        settings.Effects ??= new EffectsSettings();
        settings.Ui ??= new UiPreferences();
        settings.Coordination ??= new CoordinationSettings();
        settings.AdditionalFrequencies ??= [];

        if (settings.AllowRemoteAccess && string.IsNullOrWhiteSpace(settings.AccessKey))
        {
            settings.AccessKey = NewAccessKey();
            save = true;
        }

        if (save)
        {
            settings.Save();
        }

        return settings;
    }

    // 128 random bits, URL-safe
    internal static string NewAccessKey()
    {
        var bytes = new byte[16];
        using (var random = RandomNumberGenerator.Create())
        {
            random.GetBytes(bytes);
        }

        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Writes the settings to the file.</summary>
    public void Save()
    {
        lock (SaveLock)
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
    }

    /// <summary>Changes the settings and writes them, as one, so that changes from other threads are not lost.</summary>
    public void Save(Action<ExtensionSettings> change)
    {
        lock (SaveLock)
        {
            change(this);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
    }
}

/// <summary>The extension's keybinds, in vatSys-format InputMap JSON, or empty for none.</summary>
public sealed class KeybindSettings
{
    /// <summary>Replay Last: plays the newest transmission received, or pauses or resumes the replay.</summary>
    public string ReplayLast { get; set; } = "";

    /// <summary>Replay Coord: plays the newest line call from someone else, or pauses or resumes the replay.</summary>
    public string ReplayCoord { get; set; } = "";
}

/// <summary>A frequency in <see cref="ExtensionSettings.AdditionalFrequencies"/>.</summary>
public sealed class AdditionalFrequency
{
    /// <summary>The name it is offered and shown by, e.g. GUARD. Unique, and no station's callsign.</summary>
    public string Name { get; set; } = "";

    /// <summary>The frequency in MHz, e.g. 121.5.</summary>
    public decimal Frequency { get; set; }

    /// <summary>The frequency in Hz, or null if it is not one.</summary>
    [JsonIgnore]
    public uint? Hz => Frequency is > 0 and < 1000 ? (uint)Math.Round(Frequency * 1_000_000m) : null;
}
