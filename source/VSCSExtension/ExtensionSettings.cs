using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using vatsys;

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
    /// The secret that other devices need to control the VSCS. The QR code's address carries it. Made when the
    /// extension first starts. Delete it to make a new one, which shuts out every device that has the old one.
    /// </summary>
    public string AccessKey { get; set; } = "";

    /// <summary>Open the VSCS window, and hide vatSys's own, when vatSys starts.</summary>
    public bool OpenOnStart { get; set; } = true;

    /// <summary>
    /// The scale of the UI in the vatSys window, where 1 is the size of the vacs client. Ctrl + and Ctrl - in the window
    /// change it, and Ctrl 0 resets it to the default. Browsers opened from other devices have their own zoom.
    /// </summary>
    public double Zoom { get; set; } = DefaultZoom;

    /// <summary>Smaller than the vacs client, so that the VSCS fits beside the radar on smaller screens.</summary>
    public const double DefaultZoom = 0.75;

    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string FilePath => Path.Combine(Helpers.GetFilesFolder(), "VSCSExtension.json");

    /// <summary>Reads the settings. Writes the defaults to the file if there is none, and makes the access key.</summary>
    public static ExtensionSettings Load()
    {
        var settings = File.Exists(FilePath)
            ? JsonSerializer.Deserialize<ExtensionSettings>(File.ReadAllText(FilePath), JsonOptions)
              ?? new ExtensionSettings()
            : null;

        if (settings is null || string.IsNullOrWhiteSpace(settings.AccessKey))
        {
            settings ??= new ExtensionSettings();
            settings.AccessKey = NewAccessKey();
            settings.Save();
        }

        return settings;
    }

    // 128 random bits, URL-safe
    static string NewAccessKey()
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
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
    }
}
