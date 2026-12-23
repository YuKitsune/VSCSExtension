using Microsoft.Extensions.Logging;
using VSCSExtension.Core;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Media;
using VSCSExtension.VatSys.Attachments;
using VSCSExtension.VatSys.Input;
using VatSysExtensions.Core;

namespace VSCSExtension.VatSys;

/// <summary>
/// vatSys's audio (recording and replay), the media effects, the handoff alerts and the replay keybinds: none of them
/// if the Say Again plugin is running, as it has them all too, and none if vatSys's audio can't be reached. Start on
/// vatSys's UI thread.
/// </summary>
sealed class VatSysAudio(
    SayAgainPluginGuard guard,
    AudioAttachments attachments,
    WindowsMediaEffects mediaEffects,
    ReplayKeybinds keybinds,
    IMessageBus bus,
    TimeProvider time,
    ILoggerFactory loggerFactory,
    IErrorWindow errorWindow) : IStartable, IDisposable
{
    HandoffMonitor? _handoffs;

    public void Start()
    {
        if (!guard.Claim())
        {
            return;
        }

        if (!attachments.Start())
        {
            return;
        }

        mediaEffects.Start();
        try
        {
            var handoffs = new HandoffMonitor(bus, time, loggerFactory.CreateLogger<HandoffMonitor>(), errorWindow);
            handoffs.Start();
            _handoffs = handoffs;
        }
        catch (Exception ex)
        {
            errorWindow.ShowError(loggerFactory.CreateLogger<VatSysAudio>(),
                "Handoff alerts are unavailable. Everything else still works.", ex);
        }

        keybinds.Start();
    }

    // The rest are disposed by the container. The handoff monitor's timer is vatSys's UI thread's.
    public void Dispose()
    {
        if (_handoffs is { } handoffs)
        {
            VatSysThread.Run(handoffs.Dispose);
        }
    }
}
