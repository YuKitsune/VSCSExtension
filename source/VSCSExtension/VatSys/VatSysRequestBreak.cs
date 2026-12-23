using Microsoft.Extensions.Logging;
using VatSysExtensions.Core;
using VSCSExtension.Core.Afk;

namespace VSCSExtension.VatSys;

/// <summary>
/// vatSys's Request Break (the Tools menu), for AFK.
/// </summary>
/// <remarks>
/// vatSys has no API for it, so it is reached by reflection, if this vatSys has what is needed. If that ever fails, it
/// says so once and stops being available, so that AFK carries on without it.
/// </remarks>
sealed class VatSysRequestBreak : IRequestBreak
{
    readonly ILogger _logger;
    readonly IErrorWindow _errorWindow;
    volatile bool _supported;

    public VatSysRequestBreak(ILogger<VatSysRequestBreak> logger, IErrorWindow errorWindow)
    {
        _logger = logger;
        _errorWindow = errorWindow;

        var missing = VatSysBridge.ValidateRequestBreak();
        if (missing is null)
        {
            _supported = true;
        }
        else
        {
            // AFK still keeps your calls; it just cannot request a break
            errorWindow.ShowError(logger,
                $"AFK cannot turn on Request Break with vatSys {VatSysBridge.VatSysVersion} ({missing}). It still keeps your calls.");
        }
    }

    // vatSys only sends a break request while connected as a controller
    public bool Available => Read(VatSysBridge.CanRequestBreak);

    public bool On => Available && Read(VatSysBridge.RequestBreakOn);

    // vatSys has no setter: the Tools menu's Request Break item toggles it
    public Task Set(bool on, CancellationToken cancellationToken) => VatSysThread.Run(() =>
    {
        try
        {
            if (Available && VatSysBridge.RequestBreakOn() != on)
            {
                VatSysBridge.ToggleRequestBreak();
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
    });

    bool Read(Func<bool> read)
    {
        if (!_supported)
        {
            return false;
        }

        try
        {
            return read();
        }
        catch (Exception ex)
        {
            Failed(ex);
            return false;
        }
    }

    // Stops using Request Break, and says so once, rather than failing each time AFK looks at it
    void Failed(Exception ex)
    {
        if (!_supported)
        {
            return;
        }

        _supported = false;
        _errorWindow.ShowError(_logger, "Request Break failed.", ex);
    }
}
