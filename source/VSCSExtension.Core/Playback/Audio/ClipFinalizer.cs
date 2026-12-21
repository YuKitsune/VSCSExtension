using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System;
using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Radio;

namespace VSCSExtension.Core.Playback.Audio;

/// <summary>
/// Turns raw recordings into compressed clips on one background thread, off the audio thread.
/// Also removes duplicates: a frequency with several transceivers gets the same transmission
/// on more than one receiver (only one carries the audio), so overlapping recordings of the
/// same frequency are collapsed into the loudest one.
/// </summary>
public sealed class ClipFinalizer : IDisposable, IRecordingSink
{
    /// <summary>In stored (headroom-scaled) units; roughly 0.004 of real level.</summary>
    private const double SilenceRms = 0.0005;

    private readonly ClipStore store;
    private readonly ILogger logger;
    private readonly BlockingCollection<RawRecording> queue = new BlockingCollection<RawRecording>();
    private readonly Thread worker;
    private readonly Dictionary<long, double> rmsById = new Dictionary<long, double>();

    public ClipFinalizer(ClipStore store, ILogger logger)
    {
        this.store = store;
        this.logger = logger;
        worker = new Thread(Run) { IsBackground = true, Name = "AFVReplay finalizer", Priority = ThreadPriority.BelowNormal };
        worker.Start();
    }

    /// <summary>Queues a recording to be stored.</summary>
    public void Add(RawRecording rec)
    {
        if (queue.IsAddingCompleted) return;
        queue.TryAdd(rec);
    }

    /// <summary>Drops every recording not yet stored.</summary>
    public void DiscardPending() => DiscardPending(_ => true);

    /// <summary>Drops the transmissions not yet stored, and keeps the line calls.</summary>
    public void DiscardPendingTransmissions() => DiscardPending(r => r.FrequencyHz != 0);

    private void DiscardPending(Predicate<RawRecording> which)
    {
        var kept = new List<RawRecording>();
        while (queue.TryTake(out var rec))
        {
            if (which(rec)) Array.Clear(rec.Pcm, 0, rec.Length);
            else kept.Add(rec);
        }
        foreach (var rec in kept)
        {
            // Shut down: nothing more is stored
            if (queue.IsAddingCompleted) Array.Clear(rec.Pcm, 0, rec.Length);
            else queue.TryAdd(rec);
        }
    }

    private void Run()
    {
        foreach (var rec in queue.GetConsumingEnumerable())
        {
            try { Process(rec); }
            catch (Exception ex) { logger.LogWarning("finalize failed: {Error}", ex.GetType().Name); }
            finally { Array.Clear(rec.Pcm, 0, rec.Length); }
        }
    }

    internal void Process(RawRecording rec)
    {
        if (rec.IsSilent)
        {
            // A line call nobody spoke on: a log entry, no audio.
            var silent = new Clip(store.NextId(), rec.StartUtc, rec.EndUtc, rec.FrequencyHz, rec.Line,
                                  ParticipantsOf(rec), false, new List<byte[]>(), 0, rec.IsOwn, isSilent: true);
            store.Add(silent);
            return;
        }
        double rms = Rms(rec.Pcm, rec.Length);
        // Your own transmissions are kept however quiet: PTT held on a transmit frequency is a transmission.
        if (rms < SilenceRms && !rec.IsOwn) return;

        // Collapse duplicates of the same transmission picked up by another receiver.
        // (Line calls come from one stream per controller, so they never have duplicates.)
        if (rec.FrequencyHz != 0 && !rec.IsOwn)
        foreach (var existing in store.Snapshot())
        {
            if (existing.FrequencyHz != rec.FrequencyHz || existing.IsOwn) continue;
            bool overlaps = existing.StartUtc < rec.EndUtc && rec.StartUtc < existing.EndUtc;
            if (!overlaps || !existing.FrequencyCallsigns.Intersect(rec.Callsigns).Any()) continue;
            rmsById.TryGetValue(existing.Id, out var existingRms);
            if (existingRms >= rms) return;
            store.Remove(existing);
            rmsById.Remove(existing.Id);
            break;
        }

        var frames = OpusCodec.Encode(rec.Pcm, rec.Length);
        var clip = new Clip(store.NextId(), rec.StartUtc, rec.EndUtc, rec.FrequencyHz, rec.Line,
                            ParticipantsOf(rec), rec.Blocked, frames, rec.Length, rec.IsOwn, blockedWhileTransmitting: rec.BlockedWhileTransmitting);
        clip.SpeechLevel = AudioLevel.Speech(rec.Pcm, rec.Length);
        rmsById[clip.Id] = rms;
        store.Add(clip);
        foreach (var id in rmsById.Keys.ToList())
        {
            if (!store.Contains(id)) rmsById.Remove(id);
        }
    }

    // A transmission keeps its frequency even when nobody's callsign was caught
    private static IReadOnlyList<Participant> ParticipantsOf(RawRecording rec) =>
        rec.Participants
        ?? (rec.Callsigns.Count == 0
            ? [new FrequencyParticipant(null, null, rec.FrequencyHz)]
            : rec.Callsigns.Select(c => (Participant)new FrequencyParticipant(c, null, rec.FrequencyHz)).ToList());

    private static double Rms(short[] pcm, int len)
    {
        if (len == 0) return 0;
        double sum = 0;
        for (int i = 0; i < len; i++) { double s = pcm[i] / 32768.0; sum += s * s; }
        return Math.Sqrt(sum / len);
    }

    public void Dispose()
    {
        queue.CompleteAdding();
        worker.Join(1000);
        DiscardPending();
    }
}
