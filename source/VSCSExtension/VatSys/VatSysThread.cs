using System.Windows.Forms;
using vatsys;

namespace VSCSExtension.VatSys;

/// <summary>
/// Runs code on vatSys's UI thread. vatSys's audio, lines, and windows must only be used from there.
/// </summary>
static class VatSysThread
{
    static int _uiThreadId = -1;

    /// <summary>
    /// Remembers the current thread as vatSys's UI thread.
    /// Call from the extension's StartAsync, which the extension host runs on the UI thread.
    /// </summary>
    public static void Initialize() => _uiThreadId = Environment.CurrentManagedThreadId;

    static bool IsUiThread => Environment.CurrentManagedThreadId == _uiThreadId;

    public static Task Run(Action action) => Run(() =>
    {
        action();
        return true;
    });

    /// <summary>
    /// Runs the function on the UI thread. On the UI thread itself it runs at once, before this returns.
    /// </summary>
    public static Task<T> Run<T>(Func<T> func)
    {
        if (IsUiThread)
        {
            try
            {
                return Task.FromResult(func());
            }
            catch (Exception ex)
            {
                return Task.FromException<T>(ex);
            }
        }

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        MMI.InvokeOnGUI(() =>
        {
            try
            {
                completion.SetResult(func());
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });

        return completion.Task;
    }
}
