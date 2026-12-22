using System.Collections.Generic;
using System.Threading;
using System;
using GeoVR.Client;
using Microsoft.Extensions.Logging;
using NAudio.Wave.SampleProviders;
using NAudio.Wave;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Capture;

namespace VSCSExtension.VatSys.Hooks;

/// <summary>
/// Keeps a <see cref="ReceiverTap"/> in front of every AFV receiver and the transmission replay in the mix.
/// AFV adds and removes receivers as frequencies change and rebuilds everything on reconnect,
/// so this re-checks twice a second.
/// </summary>
internal sealed class AudioHook : IDisposable
{
    private readonly ICaptureWriter writer;
    private readonly ISampleProvider player;
    private readonly IMessageBus bus;
    private readonly ILogger logger;
    private readonly Dictionary<ReceiverSampleProvider, ReceiverTap> taps = new Dictionary<ReceiverSampleProvider, ReceiverTap>();
    private readonly object tickLock = new object();
    private SoundcardSampleProvider? current;

    /// <param name="writer">Where what the receivers hear goes.</param>
    /// <param name="player">Where transmissions are replayed, put in the mix.</param>
    /// <param name="bus">Where the receivers publish a station blocking the controller.</param>
    /// <param name="logger">Where diagnostics go.</param>
    public AudioHook(ICaptureWriter writer, ISampleProvider player, IMessageBus bus, ILogger logger)
    {
        this.writer = writer;
        this.player = player;
        this.bus = bus;
        this.logger = logger;
    }

    public void Tick()
    {
        if (!Monitor.TryEnter(tickLock)) return;
        try
        {
            SoundcardSampleProvider? ssp;
            try { ssp = VatSysBridge.GetSoundcardSampleProvider(); }
            catch (Exception ex) { logger.LogWarning("soundcard lookup failed: {Error}", ex.GetType().Name); ssp = null; }

            if (!ReferenceEquals(ssp, current))
            {
                Unhook();
                current = ssp;
                if (ssp != null) logger.LogInformation("hooked AFV soundcard");
            }
            if (current != null) Reconcile(current);
        }
        catch (Exception ex)
        {
            logger.LogWarning("tick failed: {Error}: {Detail}", ex.GetType().Name, ex.Message);
        }
        finally
        {
            Monitor.Exit(tickLock);
        }
    }

    private void Reconcile(SoundcardSampleProvider ssp)
    {
        var mixer = VatSysBridge.GetMixer(ssp);
        var sources = VatSysBridge.GetSources(mixer);
        var live = new HashSet<ReceiverSampleProvider>(VatSysBridge.GetReceivers(ssp).Values);

        lock (sources)
        {
            for (int i = sources.Count - 1; i >= 0; i--)
            {
                switch (sources[i])
                {
                    case ReceiverSampleProvider receiver:
                        var tap = new ReceiverTap(receiver, writer, bus, logger);
                        sources[i] = tap;
                        taps[receiver] = tap;
                        break;

                    case ReceiverTap existing when !live.Contains(existing.Receiver):
                        // AFV dropped this receiver but couldn't find it in the mixer (our tap was there instead).
                        sources.RemoveAt(i);
                        existing.Detach();
                        taps.Remove(existing.Receiver);
                        break;
                }
            }

            if (!sources.Contains(player) && player.WaveFormat.Equals(mixer.WaveFormat))
            {
                sources.Add(player);
            }
        }
    }

    /// <summary>Puts the original receivers back and removes the player.</summary>
    private void Unhook()
    {
        if (current != null)
        {
            try
            {
                var sources = VatSysBridge.GetSources(VatSysBridge.GetMixer(current));
                lock (sources)
                {
                    for (int i = sources.Count - 1; i >= 0; i--)
                    {
                        if (sources[i] is ReceiverTap tap) sources[i] = tap.Receiver;
                        else if (ReferenceEquals(sources[i], player)) sources.RemoveAt(i);
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning("unhook failed: {Error}", ex.GetType().Name);
            }
        }
        foreach (var tap in taps.Values) tap.Detach();
        taps.Clear();
        current = null;
    }

    public void Dispose()
    {
        lock (tickLock) Unhook();
    }
}
