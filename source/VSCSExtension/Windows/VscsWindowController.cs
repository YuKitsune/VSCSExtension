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
                _window.AlwaysOnTopChanged -= OnAlwaysOnTopChanged;
            }

            _window = value;
            if (_window is not null)
            {
                _window.FullscreenChanged += OnFullscreenChanged;
                _window.AlwaysOnTopChanged += OnAlwaysOnTopChanged;
            }
        }
    }

    public event Action<bool>? FullscreenChanged;

    public event Action<bool>? AlwaysOnTopChanged;

    public Task<bool> SetAlwaysOnTop(bool alwaysOnTop, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => GetWindow().SetAlwaysOnTop(alwaysOnTop));
    }

    public Task<bool> IsAlwaysOnTop(CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => _window is { IsDisposed: false, TopMost: true });
    }

    public Task<double> ChangeZoom(ZoomChange change, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => GetWindow().ChangeZoom(change));
    }

    public Task<bool> SetFullscreen(bool fullscreen, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => GetWindow().SetFullscreen(fullscreen));
    }

    public Task<double> GetZoom(CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => GetWindow().Zoom);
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

    void OnAlwaysOnTopChanged(bool alwaysOnTop)
    {
        AlwaysOnTopChanged?.Invoke(alwaysOnTop);
    }

    void OnFullscreenChanged(bool fullscreen)
    {
        FullscreenChanged?.Invoke(fullscreen);
    }
}
