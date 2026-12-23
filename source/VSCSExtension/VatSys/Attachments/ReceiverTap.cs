using VSCSExtension.Core.AudioProcessing;
using System.Collections.Generic;
using System;
using System.Linq;
using GeoVR.Client;
using GeoVR.Shared;
using Microsoft.Extensions.Logging;
using NAudio.Wave;
using VSCSExtension.Core.Capture;

namespace VSCSExtension.VatSys.Attachments;

/// <summary>
/// Sits in AFV's soundcard mixer in place of one receiver. Passes its audio straight through
/// unchanged and writes a copy to capture (<see cref="ICaptureWriter"/>), with AFV's markers of who is transmitting.
/// <para>
/// Blocked transmissions: while you transmit, AFV mutes the receivers you're transmitting on, and a muted
/// receiver drops every packet (SoundcardSampleProvider.AddOpusSamples), so a station transmitting at the
/// same time is never heard or seen. When you're transmitting and AFV has muted this receiver, the tap un-mutes
/// it and outputs silence itself instead: you hear exactly what AFV would have given you (nothing), but the
/// transmission is recorded, and capture is told it was heard over yours (capture publishes that it blocked you).
/// When you stop transmitting the silence ends, so the rest of their transmission plays as it normally would.
/// </para>
/// </summary>
sealed class ReceiverTap : ISampleProvider
{
    static int lastId;
    readonly ICaptureWriter writer;
    readonly SourceId source = SourceId.Receiver("rx" + System.Threading.Interlocked.Increment(ref lastId));
    short[] samples = new short[4800]; // audio thread only
    readonly ILogger logger;
    volatile bool detached;

    volatile bool silencing;   // we un-muted this receiver for your transmission: output nothing
    IReadOnlyList<string> speakers = []; // audio thread only: who capture was last told is transmitting
    bool speakersWhileTransmitting;      // audio thread only: and that it was over your transmission

    /// <param name="receiver">The receiver it stands in for.</param>
    /// <param name="writer">Where what it hears goes.</param>
    /// <param name="logger">Where diagnostics go.</param>
    public ReceiverTap(ReceiverSampleProvider receiver, ICaptureWriter writer, ILogger logger)
    {
        Receiver = receiver;
        this.logger = logger;
        this.writer = writer;
        receiver.ReceivingCallsignsChanged += Receiver_ReceivingCallsignsChanged;
    }

    public ReceiverSampleProvider Receiver { get; }

    public WaveFormat WaveFormat => Receiver.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        if (!detached)
        {
            FollowTransmit();
        }

        int n = Receiver.Read(buffer, offset, count);
        if (!detached)
        {
            try { Write(buffer, offset, n); }
            catch (Exception ex) { logger.LogWarning("tap write failed: {Error}", ex.GetType().Name); }
        }
        // What AFV itself would have played while you transmit: nothing.
        if (silencing && n > 0)
        {
            Array.Clear(buffer, offset, n);
        }

        return n;
    }

    // The mix, in stored units
    void Write(float[] buffer, int offset, int count)
    {
        if (count <= 0)
        {
            return;
        }

        if (samples.Length < count)
        {
            samples = new short[count];
        }

        writer.Audio(source, samples, CaptureFormat.FromMix(buffer, offset, count, samples));
    }

    void FollowTransmit()
    {
        try
        {
            bool tx = vatsys.Audio.Transmitting;
            // Once silencing, keep it up until you stop transmitting: the receiver is un-muted, so stopping early would
            // let through the transmission that blocks yours.
            if (tx && Receiver.Mute)
            {
                // AFV muted this receiver for your transmission. Silence it ourselves so its packets still arrive.
                silencing = true;
                Receiver.Mute = false;
            }
            else if (!tx && silencing)
            {
                silencing = false;
                // Still heard, but no longer over your transmission
                if (speakersWhileTransmitting)
                {
                    WriteSpeakers(speakers, whileTransmitting: false);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning("tap transmit check failed: {Error}", ex.GetType().Name);
            try { GiveMuteBack(); } catch { }
        }
    }

    // AFV raises this from inside Receiver.Read, on the audio thread, before producing the block.
    void Receiver_ReceivingCallsignsChanged(object sender, TransceiverReceivingCallsignsChangedEventArgs e)
    {
        if (detached)
        {
            return;
        }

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
                    if (string.IsNullOrWhiteSpace(c))
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(own) && string.Equals(c, own, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    others.Add(c);
                }
                WriteSpeakers(others, whileTransmitting: true);
                return;
            }
            WriteSpeakers(callsigns?.ToList() ?? [], whileTransmitting: false);
        }
        catch (Exception ex) { logger.LogWarning("tap event failed: {Error}", ex.GetType().Name); }
    }

    void WriteSpeakers(IReadOnlyList<string> callsigns, bool whileTransmitting)
    {
        speakers = callsigns;
        speakersWhileTransmitting = whileTransmitting;
        writer.Speakers(source, Receiver.Frequency, callsigns, whileTransmitting);
    }

    string? SafeOwnCallsign()
    {
        try { return vatsys.Network.Callsign; }
        catch { return null; }
    }

    /// <summary>If we took AFV's mute for a transmission still going on, puts it back (AFV's own half-duplex again).</summary>
    void GiveMuteBack()
    {
        if (!silencing)
        {
            return;
        }

        silencing = false;
        bool tx;
        try { tx = vatsys.Audio.Transmitting; }
        catch { tx = true; } // can't tell: err on the side of hearing nothing while you transmit
        if (tx)
        {
            Receiver.Mute = true;
        }
    }

    public void Detach()
    {
        detached = true;
        Receiver.ReceivingCallsignsChanged -= Receiver_ReceivingCallsignsChanged;
        writer.Gone(source);
        // The bare receiver goes back in the mix: it must not be left un-muted mid-transmission.
        try { GiveMuteBack(); } catch (Exception ex) { logger.LogWarning("tap re-mute failed: {Error}", ex.GetType().Name); }
    }
}
