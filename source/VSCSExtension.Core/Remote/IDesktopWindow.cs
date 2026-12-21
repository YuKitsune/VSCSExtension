namespace VSCSExtension.Core.Remote;

/// <summary>How to change the zoom of the UI.</summary>
public enum ZoomChange
{
    Increase,
    Decrease,
    Reset,
}

/// <summary>
/// The window in vatSys that shows the UI. The UI in that window zooms it and makes it full screen through the
/// extension. A UI in a browser zooms and goes full screen in the browser instead.
/// </summary>
public interface IDesktopWindow
{
    /// <summary>The zoom of the UI, where 1 is the size of the vacs client.</summary>
    Task<double> GetZoom(CancellationToken cancellationToken);

    /// <summary>Changes the zoom of the UI. Returns the new zoom, where 1 is the size of the vacs client.</summary>
    Task<double> ChangeZoom(ZoomChange change, CancellationToken cancellationToken);

    /// <summary>Makes the window fill its screen, or not. Returns whether it is now full screen.</summary>
    Task<bool> SetFullscreen(bool fullscreen, CancellationToken cancellationToken);

    /// <summary>Whether the window is full screen.</summary>
    Task<bool> IsFullscreen(CancellationToken cancellationToken);

    /// <summary>Raised, with whether the window is now full screen, when that changes. Can be raised on any thread.</summary>
    event Action<bool>? FullscreenChanged;

    /// <summary>
    /// Shrinks the window to one key (mini mode), or gives it back its size. Returns whether it is now in mini mode.
    /// </summary>
    Task<bool> SetMini(bool mini, CancellationToken cancellationToken);

    /// <summary>Whether the window is in mini mode.</summary>
    Task<bool> IsMini(CancellationToken cancellationToken);

    /// <summary>Raised, with whether the window is now in mini mode, when that changes. Can be raised on any thread.</summary>
    event Action<bool>? MiniChanged;

    /// <summary>Keeps the window above other windows, or not. Returns whether it now is.</summary>
    Task<bool> SetAlwaysOnTop(bool alwaysOnTop, CancellationToken cancellationToken);

    /// <summary>Whether the window is kept above other windows.</summary>
    Task<bool> IsAlwaysOnTop(CancellationToken cancellationToken);

    /// <summary>Raised, with whether the window is now kept on top, when that changes. Can be raised on any thread.</summary>
    event Action<bool>? AlwaysOnTopChanged;
}
