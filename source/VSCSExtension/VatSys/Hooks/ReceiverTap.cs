using System.Collections.Generic;
using System;
using GeoVR.Client;
using GeoVR.Shared;
using Microsoft.Extensions.Logging;
using NAudio.Wave;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Playback.Audio;

namespace VSCSExtension.VatSys.Hooks;

/// <summary>
/// Sits in AFV's soundcard mixer in place of one receiver. Passes its audio straight through
/// unchanged and copies it to a <see cref="ClipRecorder"/>.
/// <para>
/// Blocked transmissions: while you transmit, AFV mutes the receivers you're transmitting on, and a muted
/// receiver drops every packet (SoundcardSampleProvider.AddOpusSamples), so a station transmitting at the
/// same time is never heard or seen. When you're transmitting and AFV has muted this receiver, the tap un-mutes
/// it and outputs silence itself instead: you hear exactly what AFV would have given you (nothing), but the
/// transmission is recorded and <see cref="BlockedWhileTransmitting"/> is published, with <see cref="BlockingStarted"/> and
/// <see cref="BlockingEnded"/> while the station is heard over the transmission. When you stop transmitting the
/// silence ends, so the rest of their transmission plays as it normally would.
/// </para>
/// </summary>
internal sealed class ReceiverTap : ISampleProvider
{
    private readonly ClipRecorder recorder;
    private readonly ILogger logger;
    private readonly IMessageBus bus;
    private volatile bool detached;

    private volatile bool silencing;   // we un-muted this receiver for your transmission: output nothing
    private bool reported;             // audio thread only: a station blocking this transmission has been reported
    private readonly object blockingSync = new object();
    private bool blocking;             // a station is blocking your transmission on it right now, under blockingSync

    /// <param name="receiver">The receiver it stands in for.</param>
    /// <param name="sink">Where the transmissions it records go.</param>
    /// <param name="bus">Where <see cref="BlockedWhileTransmitting"/> and the recorder's messages are published.</param>
    /// <param name="time">The time.</param>
    /// <param name="logger">Where diagnostics go.</param>
    public ReceiverTap(ReceiverSampleProvider receiver, IRecordingSink sink, IMessageBus bus, TimeProvider time, ILogger logger)
    {
        Receiver = receiver;
        this.bus = bus;
        this.logger = logger;
        recorder = new ClipRecorder(sink, bus, time);
        receiver.ReceivingCallsignsChanged += Receiver_ReceivingCallsignsChanged;
    }

    public ReceiverSampleProvider Receiver { get; }

    public WaveFormat WaveFormat => Receiver.WaveFormat;

    public bool IsRecording => recorder.IsRecording;

    /// <summary>True while this receiver is held silent for your transmission (see the class remarks).</summary>
    public bool IsSilencing => silencing;

    public int Read(float[] buffer, int offset, int count)
    {
        if (!detached) FollowTransmit();
        int n = Receiver.Read(buffer, offset, count);
        if (!detached)
        {
            try { recorder.Process(buffer, offset, n); }
            catch (Exception ex) { logger.LogWarning("tap process failed: {Error}", ex.GetType().Name); recorder.RequestReset(); }
        }
        // What AFV itself would have played while you transmit: nothing.
        if (silencing && n > 0) Array.Clear(buffer, offset, n);
        return n;
    }

    private void FollowTransmit()
    {
        try
        {
            bool tx = vatsys.Audio.Transmitting;
            // Once silencing, keep it up until you stop transmitting: the receiver is un-muted, so stopping early would
            // let through the transmission that blocks yours.
            if (tx && Receiver.Mute)
            {
                // AFV muted this receiver for your transmission. Silence it ourselves so its packets still arrive.
                if (!silencing) reported = false;
                silencing = true;
                Receiver.Mute = false;
            }
            else if (!tx && silencing)
            {
                silencing = false;
                SetBlocking(false);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning("tap transmit check failed: {Error}", ex.GetType().Name);
            try { GiveMuteBack(); } catch { }
        }
    }

    // AFV raises this from inside Receiver.Read, on the audio thread, before producing the block.
    private void Receiver_ReceivingCallsignsChanged(object sender, TransceiverReceivingCallsignsChangedEventArgs e)
    {
        if (detached) return;
        try
        {
            IList<string>? callsigns = e.ReceivingCallsigns;
            if (silencing && callsigns != null && callsigns.Count > 0)
            {
                // In case AFV ever sends your own transmission back: you aren't blocking yourself.
                string? own = SafeOwnCallsign();
                var others = new List<string>(callsigns.Count);
                foreach (var c in callsigns)
                {
                    if (string.IsNullOrWhiteSpace(c)) continue;
                    if (!string.IsNullOrEmpty(own) && string.Equals(c, own, StringComparison.OrdinalIgnoreCase)) continue;
                    others.Add(c);
                }
                recorder.OnCallsignsChanged(others, Receiver.Frequency);
                SetBlocking(others.Count > 0);
                if (others.Count > 0)
                {
                    recorder.MarkBlockedWhileTransmitting();
                    if (!reported)
                    {
                        reported = true;
                        bus.Publish(new BlockedWhileTransmitting(Receiver.Frequency, others[0]));
                    }
                }
                return;
            }
            SetBlocking(false);
            recorder.OnCallsignsChanged(callsigns ?? [], Receiver.Frequency);
        }
        catch (Exception ex) { logger.LogWarning("tap event failed: {Error}", ex.GetType().Name); }
    }

    // Publishes the change, if it is one. From the audio thread, or the hook's when it detaches. Published under the
    // lock, so a start and its end can't arrive the wrong way round.
    private void SetBlocking(bool now)
    {
        lock (blockingSync)
        {
            if (blocking == now) return;
            blocking = now;
            if (now) bus.Publish(new BlockingStarted(Receiver.Frequency));
            else bus.Publish(new BlockingEnded(Receiver.Frequency));
        }
    }

    private string? SafeOwnCallsign()
    {
        try { return vatsys.Network.Callsign; }
        catch { return null; }
    }

    /// <summary>If we took AFV's mute for a transmission still going on, puts it back (AFV's own half-duplex again).</summary>
    private void GiveMuteBack()
    {
        if (!silencing) return;
        silencing = false;
        SetBlocking(false);
        bool tx;
        try { tx = vatsys.Audio.Transmitting; }
        catch { tx = true; } // can't tell: err on the side of hearing nothing while you transmit
        if (tx) Receiver.Mute = true;
    }

    public void ResetRecording() => recorder.RequestReset();

    public void Detach()
    {
        detached = true;
        Receiver.ReceivingCallsignsChanged -= Receiver_ReceivingCallsignsChanged;
        recorder.RequestReset();
        // The bare receiver goes back in the mix: it must not be left un-muted mid-transmission.
        try { GiveMuteBack(); } catch (Exception ex) { logger.LogWarning("tap re-mute failed: {Error}", ex.GetType().Name); }
    }
}
