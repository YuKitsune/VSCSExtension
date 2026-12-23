using System;
using System.Collections.Generic;
using GeoVR.Client;
using Microsoft.Extensions.Logging;
using NAudio.Wave;
using VSCSExtension.Core.Capture;

namespace VSCSExtension.VatSys.Attachments;

/// <summary>
/// Attached to AFV's soundcard: keeps a <see cref="ReceiverTap"/> in front of every receiver in its mix, and the
/// transmission replay in it. AFV adds and removes receivers as frequencies change, so each tick checks them again.
/// Disposing puts the receivers back and takes the replay out.
/// </summary>
sealed class ReceiverTaps : ITickable, IDisposable
{
    readonly SoundcardSampleProvider _soundcard;
    readonly ICaptureWriter _writer;
    readonly ISampleProvider _player;
    readonly ILogger _logger;
    readonly Dictionary<ReceiverSampleProvider, ReceiverTap> _taps = new();

    /// <param name="soundcard">AFV's soundcard.</param>
    /// <param name="writer">Where what the receivers hear goes.</param>
    /// <param name="player">Where transmissions are replayed, put in the mix.</param>
    /// <param name="logger">Where diagnostics go.</param>
    public ReceiverTaps(SoundcardSampleProvider soundcard, ICaptureWriter writer, ISampleProvider player, ILogger logger)
    {
        _soundcard = soundcard;
        _writer = writer;
        _player = player;
        _logger = logger;
    }

    public void Tick()
    {
        var mixer = VatSysBridge.GetMixer(_soundcard);
        var sources = VatSysBridge.GetSources(mixer);
        var live = new HashSet<ReceiverSampleProvider>(VatSysBridge.GetReceivers(_soundcard).Values);

        lock (sources)
        {
            for (var i = sources.Count - 1; i >= 0; i--)
            {
                switch (sources[i])
                {
                    case ReceiverSampleProvider receiver:
                        var tap = new ReceiverTap(receiver, _writer, _logger);
                        sources[i] = tap;
                        _taps[receiver] = tap;
                        break;

                    case ReceiverTap existing when !live.Contains(existing.Receiver):
                        // AFV dropped this receiver but couldn't find it in the mixer (our tap was there instead)
                        sources.RemoveAt(i);
                        existing.Detach();
                        _taps.Remove(existing.Receiver);
                        break;
                }
            }

            if (!sources.Contains(_player) && _player.WaveFormat.Equals(mixer.WaveFormat))
            {
                sources.Add(_player);
            }
        }
    }

    /// <summary>Puts the receivers back and takes the replay out.</summary>
    public void Dispose()
    {
        try
        {
            var sources = VatSysBridge.GetSources(VatSysBridge.GetMixer(_soundcard));
            lock (sources)
            {
                for (var i = sources.Count - 1; i >= 0; i--)
                {
                    if (sources[i] is ReceiverTap tap)
                    {
                        sources[i] = tap.Receiver;
                    }
                    else if (ReferenceEquals(sources[i], _player))
                    {
                        sources.RemoveAt(i);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning("unhook failed: {Error}", ex.GetType().Name);
        }

        foreach (var tap in _taps.Values)
        {
            tap.Detach();
        }

        _taps.Clear();
    }
}
