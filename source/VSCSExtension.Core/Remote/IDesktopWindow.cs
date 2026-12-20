namespace VSCSExtension.Core.Remote;

/// <summary>How to change the zoom of the UI.</summary>
public enum ZoomChange
{
    Increase,
    Decrease,
    Reset,
}

/// <summary>An edge or corner of the window, to resize it by.</summary>
public enum WindowEdge
{
    Left,
    Right,
    Top,
    Bottom,
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

/// <summary>
/// The window in vatSys that shows the UI. The UI in that window zooms it and makes it full screen through the
/// extension. A UI in a browser zooms and goes full screen in the browser instead.
/// </summary>
public interface IDesktopWindow
{
    /// <summary>Changes the zoom of the UI. Returns the new zoom, where 1 is the size of the vacs client.</summary>
    Task<double> ChangeZoom(ZoomChange change, CancellationToken cancellationToken);

    /// <summary>Makes the window fill its screen, or not. Returns whether it is now full screen.</summary>
    Task<bool> SetFullscreen(bool fullscreen, CancellationToken cancellationToken);

    /// <summary>
    /// Moves the window with the mouse while the left button is down, as dragging a title bar does. The window has no
    /// title bar, so the UI's top bar asks for this when pressed.
    /// </summary>
    Task BeginDrag(CancellationToken cancellationToken);

    /// <summary>
    /// Resizes the window by the edge with the mouse while the left button is down, as dragging a frame does. The
    /// window has no frame, so the UI's edges ask for this when pressed.
    /// </summary>
    Task BeginResize(WindowEdge edge, CancellationToken cancellationToken);

    /// <summary>Whether the window is full screen.</summary>
    Task<bool> IsFullscreen(CancellationToken cancellationToken);

    /// <summary>Raised, with whether the window is now full screen, when that changes. Can be raised on any thread.</summary>
    event Action<bool>? FullscreenChanged;
}
