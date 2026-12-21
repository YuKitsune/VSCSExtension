using System.Globalization;
using VSCSExtension.Core.Radio;
using VSCSExtension.Core.Remote;
using VSCSExtension.VatSys;

namespace VSCSExtension.Windows;

/// <summary>
/// Lets the UI zoom the VSCS window and make it full screen. The commands come from the web server's threads, so it
/// runs them on vatSys's UI thread. Titles the window with the frequencies the controller receives on.
/// </summary>
sealed class VscsWindowController : IDesktopWindow, IDisposable
{
    readonly IRadioProvider _radio;
    VscsBrowserWindow? _window;

    public VscsWindowController(IRadioProvider radio)
    {
        _radio = radio;
        _radio.StationsChanged += OnStationsChanged;
    }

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
                _window.MiniChanged -= OnMiniChanged;
            }

            _window = value;
            if (_window is not null)
            {
                _window.FullscreenChanged += OnFullscreenChanged;
                _window.AlwaysOnTopChanged += OnAlwaysOnTopChanged;
                _window.MiniChanged += OnMiniChanged;
                UpdateTitle();
            }
        }
    }

    public event Action<bool>? FullscreenChanged;

    public event Action<bool>? AlwaysOnTopChanged;

    public event Action<bool>? MiniChanged;

    public Task<bool> SetMini(bool mini, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => GetWindow().SetMini(mini));
    }

    public Task<bool> IsMini(CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() => _window is { IsDisposed: false, IsMini: true });
    }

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

    void OnMiniChanged(bool mini)
    {
        MiniChanged?.Invoke(mini);
    }

    void OnStationsChanged(object? sender, EventArgs e)
    {
        _ = VatSysThread.Run(UpdateTitle);
    }

    // On vatSys's UI thread. The frequencies with RX on, in the order of the VSCS: "118.500 / 124.200". Just "VSCS"
    // while there are none.
    void UpdateTitle()
    {
        if (_window is not { IsDisposed: false } window)
        {
            return;
        }

        var frequencies = _radio.GetStations()
            .Where(s => s.Receive)
            .Select(s => (s.Frequency / 1_000_000.0).ToString("0.000", CultureInfo.InvariantCulture))
            .Distinct()
            .ToList();
        var title = frequencies.Count > 0 ? string.Join(" / ", frequencies) : "VSCS";
        if (window.Text != title)
        {
            window.Text = title;
        }
    }

    public void Dispose()
    {
        _radio.StationsChanged -= OnStationsChanged;
    }
}
