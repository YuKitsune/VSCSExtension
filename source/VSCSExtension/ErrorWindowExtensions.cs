using Microsoft.Extensions.Logging;
using VatSysExtensions.Core;
using VSCSExtension.VatSys;

namespace VSCSExtension;

static class ErrorWindowExtensions
{
    /// <summary>
    /// Logs an error, and shows it to the controller in vatSys's error window. Can be called on any thread, such as
    /// vatSys's audio threads: the window is shown on vatSys's UI thread.
    /// </summary>
    public static void ShowError(this IErrorWindow errorWindow, ILogger logger, string message, Exception? exception = null)
    {
        logger.LogError(exception, "{Error}", message);
        var shown = exception is null ? message : $"{message} ({exception.Message})";
        _ = VatSysThread.Run(() => errorWindow.Show(shown));
    }
}
