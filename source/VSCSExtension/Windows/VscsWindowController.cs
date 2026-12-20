using System.Windows.Forms;
using VSCSExtension.Core.Remote;
using VSCSExtension.VatSys;

namespace VSCSExtension.Windows;

/// <summary>
/// Lets the UI zoom the VSCS window and make it full screen. The commands come from the web server's threads, so it
/// runs them on vatSys's UI thread.
/// </summary>
sealed class VscsWindowController : IDesktopWindow
{
    VscsBrowserWindow? _window;

    /// <summary>The open window, or null. Set on vatSys's UI thread.</summary>
    public VscsBrowserWindow? Window
    {
        get => _window;
        set
        {
            if (_window is not null)
            {
                _window.FullscreenChanged -= OnFullscreenChanged;
            }

            _window = value;
            if (_window is not null)
            {
                _window.FullscreenChanged += OnFullscreenChanged;
            }
        }
    }

    public event Action<bool>? FullscreenChanged;

    public Task<double> ChangeZoom(ZoomChange change, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => GetWindow().ChangeZoom(change));
    }

    public Task<bool> SetFullscreen(bool fullscreen, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => GetWindow().SetFullscreen(fullscreen));
    }

    public Task BeginDrag(CancellationToken cancellationToken)
    {
        // Windows' move loop runs until the button is let go, so start it after the reply goes, not before
        return VatSysThread.Run(() =>
        {
            var window = GetWindow();
            window.BeginInvoke(new MethodInvoker(window.BeginDrag));
        });
    }

    public Task BeginResize(WindowEdge edge, CancellationToken cancellationToken)
    {
        // As BeginDrag: the resize loop runs until the button is let go
        return VatSysThread.Run(() =>
        {
            var window = GetWindow();
            window.BeginInvoke(new MethodInvoker(() => window.BeginResize(edge)));
        });
    }

    public Task<bool> IsFullscreen(CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => _window is { IsDisposed: false, IsFullscreen: true });
    }

    VscsBrowserWindow GetWindow()
    {
        return _window is { IsDisposed: false } window
            ? window
            : throw new InvalidOperationException("The VSCS window is not open");
    }

    void OnFullscreenChanged(bool fullscreen)
    {
        FullscreenChanged?.Invoke(fullscreen);
    }
}
