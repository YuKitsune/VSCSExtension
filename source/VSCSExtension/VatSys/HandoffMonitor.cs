using VSCSExtension.Core.Alerts.Messages;
using System.Collections.Generic;
using System.Windows.Forms;
using System;
using Microsoft.Extensions.Logging;
using Timer = System.Windows.Forms.Timer;
using VatSysExtensions.Core;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.VatSys;

/// <summary>
/// Handoff Alert's vatSys side: four times a second, on vatSys's UI thread (where its flight plans and tracks can safely
/// be read), publishes every plan's handoff state (<see cref="HandoffsSeen"/>), and Alerts decides on the tones.
/// Refusals come from vatSys's "Handoff refused by ..." error (<see cref="HandoffRefused"/>).
/// </summary>
sealed class HandoffMonitor : IDisposable
{
    readonly IMessageBus bus;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly IErrorWindow errorWindow;
    readonly Timer timer = new Timer { Interval = 250 };
    readonly DateTime started;
    bool failed, checkedForOldPlugin;

    /// <param name="bus">Where the handoffs are published.</param>
    /// <param name="time">The time.</param>
    /// <param name="logger">Where diagnostics go.</param>
    /// <param name="errorWindow">Where the controller is told if it stops working.</param>
    public HandoffMonitor(IMessageBus bus, TimeProvider time, ILogger logger, IErrorWindow errorWindow)
    {
        this.bus = bus;
        this.time = time;
        this.logger = logger;
        this.errorWindow = errorWindow;
        started = Now();
        timer.Tick += (s, e) => Tick();
    }

    DateTime Now() => time.GetUtcNow().UtcDateTime;

    public void Start()
    {
        vatsys.Errors.ErrorsChanged += OnErrorsChanged;
        timer.Start();
    }

    internal void Tick()
    {
        if (failed)
        {
            return;
        }

        try
        {
            CheckForOldPlugin();
            bus.Publish(new HandoffsSeen(VatSysBridge.GetHandoffs()));
        }
        catch (Exception ex)
        {
            // Never let it affect vatSys or the rest of the extension.
            failed = true;
            timer.Stop();
            errorWindow.ShowError(logger, "Handoff alerts stopped working and have been switched off until vatSys restarts.", ex);
        }
    }

    void OnErrorsChanged(object sender, vatsys.Errors.ErrorArgs e)
    {
        try
        {
            if (!failed && !e.Removed && HandoffTracker.IsRefusal(e.Error?.Message))
            {
                bus.Publish(new HandoffRefused());
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning("handoff refusal check failed: {Error}", ex.GetType().Name);
        }
    }

    /// <summary>
    /// Matt's separate Handoff Alert plugin plays the same tones, so with both you'd hear each twice.
    /// Says so once (vatSys may load it a moment after this extension, so this waits a little first).
    /// Nothing here is switched off.
    /// </summary>
    void CheckForOldPlugin()
    {
        if (checkedForOldPlugin || Now() - started < TimeSpan.FromSeconds(10))
        {
            return;
        }

        checkedForOldPlugin = true;
        if (VatSysBridge.HandoffAlertPluginLoaded())
        {
            errorWindow.ShowError(logger, "The VSCS Extension now includes Handoff Alert. The separate Handoff Alert plugin is also installed, so with both on you'll hear each handoff tone twice. Remove HandoffAlertPlugin.dll from your Plugins folder.");
        }
    }

    public void Dispose()
    {
        timer.Stop();
        timer.Dispose();
        try { vatsys.Errors.ErrorsChanged -= OnErrorsChanged; } catch { }
    }
}
