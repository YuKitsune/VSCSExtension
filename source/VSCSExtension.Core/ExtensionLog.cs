using Microsoft.Extensions.Logging;

namespace VSCSExtension.Core;

/// <summary>
/// Diagnostics for the parts that run inside vatSys's audio: recording and playback, the alerts, AFK, and the media
/// effects. Deliberately never given callsigns, frequencies or audio: privacy matters more than debug detail.
/// </summary>
/// <remarks>
/// Static, because the recorders run on vatSys's audio threads deep inside its mixers, where passing a logger along is
/// awkward. The extension sets <see cref="Logger"/> and <see cref="ShowError"/> when it starts, and clears them when it
/// stops. Each build of the extension has its own copy (ILRepack merges Core into it), so a reload starts
/// clean.
/// </remarks>
public static class ExtensionLog
{
    /// <summary>Where diagnostics go. Null: nowhere.</summary>
    public static ILogger? Logger { get; set; }

    /// <summary>Shows an error to the controller (vatSys's error window). Null: it is only logged.</summary>
    public static Action<string>? ShowError { get; set; }

    public static void Info(string message)
    {
        try
        {
            Logger?.LogInformation("{Message}", message);
        }
        catch
        {
            // Never let logging reach vatSys's audio threads
        }
    }

    public static void Warn(string message)
    {
        try
        {
            Logger?.LogWarning("{Message}", message);
        }
        catch
        {
            // Never let logging reach vatSys's audio threads
        }
    }

    /// <summary>Logs the error, and shows it to the controller.</summary>
    public static void UserError(string message, Exception? exception = null)
    {
        Warn(message + (exception is null ? "" : $" ({exception.GetType().Name}: {exception.Message})"));
        try
        {
            ShowError?.Invoke(exception is null ? message : $"{message} ({exception.Message})");
        }
        catch
        {
            // vatSys is closing
        }
    }
}
