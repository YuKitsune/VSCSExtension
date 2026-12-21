using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using vatsys;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Playback;

namespace VSCSExtension;

/// <summary>
/// The extension's settings, in VSCSExtension.json in the vatSys Files folder.
/// </summary>
public sealed class ExtensionSettings
{
    /// <summary>The port of the UI's web server. VACS uses 9600, so this is different by default.</summary>
    public int Port { get; set; } = 9610;

    /// <summary>
    /// Serve the UI to other devices on the network, not only this computer. The QR code button in the UI turns it on.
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
    /// The scale of the UI in the vatSys window, where 1 is the size of the vacs client. The settings' zoom keys change
    /// it, and reset it to the default. Browsers opened from other devices have their own zoom.
    /// </summary>
    public double Zoom { get; set; } = DefaultZoom;

    /// <summary>Keep the VSCS window above other windows (the settings' Always on Top key).</summary>
    public bool AlwaysOnTop { get; set; }

    /// <summary>Smaller than the vacs client, so that the VSCS fits beside the radar on smaller screens.</summary>
    public const double DefaultZoom = 0.75;

    /// <summary>Recording and replay (the Play Back settings, and the replay keybinds in vatSys's Keyboard window).</summary>
    public PlaybackSettings Playback { get; set; } = new();

    /// <summary>The handoff and Blocked alerts.</summary>
    public AlertSettings Alerts { get; set; } = new();

    /// <summary>Pause Media and Duck Discord.</summary>
    public EffectsSettings Effects { get; set; } = new();

    /// <summary>
    /// The settings from before recording, the alerts and the effects had their own sections. Read once, into them, and
    /// then left out of the file.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LegacySayAgainSettings? SayAgain { get; set; }

    // The features save from the web server's threads
    static readonly object SaveLock = new();

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FilePath => Path.Combine(Helpers.GetFilesFolder(), "VSCSExtension.json");

    /// <summary>
    /// Reads the settings. Writes the defaults to the file if there is none. Makes the access key if access from other
    /// devices is on without one (the key was deleted from the file, say).
    /// </summary>
    /// <remarks>
    /// A file from before the Playback section was added has its old SayAgain section moved into the new sections. With
    /// neither, as on the first start, the standalone Say Again plugin's settings are brought across, if it was used on
    /// this computer.
    /// </remarks>
    public static ExtensionSettings Load()
    {
        var json = File.Exists(FilePath) ? File.ReadAllText(FilePath) : null;
        var settings = json is null ? null : JsonSerializer.Deserialize<ExtensionSettings>(json, JsonOptions);
        var save = settings is null;
        settings ??= new ExtensionSettings();

        if (json is null || !HasProperty(json, nameof(Playback)))
        {
            if ((settings.SayAgain ?? LegacySayAgainSettings.ImportFromStandalonePlugin()) is { } legacy)
            {
                legacy.MoveTo(settings);
            }

            settings.SayAgain = null;
            save = true;
        }

        // A section set to null by hand goes back to its defaults
        settings.Playback ??= new PlaybackSettings();
        settings.Alerts ??= new AlertSettings();
        settings.Effects ??= new EffectsSettings();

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

    static bool HasProperty(string json, string name)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty(name, out _);
        }
        catch (JsonException)
        {
            return false;
        }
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
