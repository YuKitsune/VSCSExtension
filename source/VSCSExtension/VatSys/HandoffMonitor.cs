using VSCSExtension.Core.Alerts.Messages;
using System.Collections.Generic;
using System.Windows.Forms;
using System;
using Microsoft.Extensions.Logging;
using Timer = System.Windows.Forms.Timer;
using VatSysExtensions.Core;
using VSCSExtension.Core.Alerts;
using VSCSExtension.VatSys.Hooks;

namespace VSCSExtension.VatSys;

/// <summary>
/// Handoff Alert's vatSys side: four times a second, on vatSys's UI thread (where its flight plans and
/// tracks can safely be read), feeds every plan's handoff state to <see cref="HandoffTracker"/> and plays
/// what it reports. Refusals come from vatSys's "Handoff refused by ..." error.
/// </summary>
internal sealed class HandoffMonitor : IDisposable
{
    private readonly HandoffTracker tracker = new HandoffTracker();
    private readonly AlertService alerts;
    private readonly TimeProvider time;
    private readonly ILogger logger;
    private readonly IErrorWindow errorWindow;
    private readonly Timer timer = new Timer { Interval = 250 };
    private readonly DateTime started;
    private bool failed, checkedForOldPlugin;

    /// <param name="alerts">Whether Handoff Alert is on and how often it repeats, and where its tones play.</param>
    /// <param name="time">The time.</param>
    /// <param name="logger">Where diagnostics go.</param>
    /// <param name="errorWindow">Where the controller is told if it stops working.</param>
    public HandoffMonitor(AlertService alerts, TimeProvider time, ILogger logger, IErrorWindow errorWindow)
    {
        this.alerts = alerts;
        this.time = time;
        this.logger = logger;
        this.errorWindow = errorWindow;
        started = Now();
        timer.Tick += (s, e) => Tick();
    }

    private DateTime Now() => time.GetUtcNow().UtcDateTime;

    public int Waiting => tracker.Waiting;

    public void Start()
    {
        vatsys.Errors.ErrorsChanged += OnErrorsChanged;
        timer.Start();
    }

    internal void Tick()
    {
        if (failed) return;
        try
        {
            CheckForOldPlugin();
            var settings = alerts.Settings;
            foreach (var e in tracker.Update(VatSysBridge.GetHandoffSnapshots(), Now(), settings.HandoffAlert, settings.HandoffRepeat()))
                alerts.Tones.Play(e == HandoffEvent.Accepted ? AlertTone.Accepted : AlertTone.Incoming);
        }
        catch (Exception ex)
        {
            // Never let it affect vatSys or the rest of the extension.
            failed = true;
            timer.Stop();
            errorWindow.ShowError(logger, "Handoff alerts stopped working and have been switched off until vatSys restarts.", ex);
        }
    }

    private void OnErrorsChanged(object sender, vatsys.Errors.ErrorArgs e)
    {
        try
        {
            if (!failed && !e.Removed && HandoffTracker.IsRefusal(e.Error?.Message) && alerts.Settings.HandoffAlert)
                alerts.Tones.Play(AlertTone.Refused);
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
    private void CheckForOldPlugin()
    {
        if (checkedForOldPlugin || Now() - started < TimeSpan.FromSeconds(10)) return;
        checkedForOldPlugin = true;
        if (VatSysBridge.HandoffAlertPluginLoaded())
            errorWindow.ShowError(logger, "The VSCS Extension now includes Handoff Alert. The separate Handoff Alert plugin is also installed, so with both on you'll hear each handoff tone twice. Remove HandoffAlertPlugin.dll from your Plugins folder.");
    }

    public void Dispose()
    {
        timer.Stop();
        timer.Dispose();
        try { vatsys.Errors.ErrorsChanged -= OnErrorsChanged; } catch { }
    }
}
