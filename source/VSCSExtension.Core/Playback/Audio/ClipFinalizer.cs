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
    private readonly BlockingCollection<Pending> queue = new BlockingCollection<Pending>();
    private readonly Thread worker;
    private readonly Dictionary<long, double> rmsById = new Dictionary<long, double>();

    // A recording is stored, or the pending ones discarded, one at a time: a recording being encoded when they are
    // discarded is dropped, never stored after
    private readonly object storing = new object();
    private int discards;             // how many times everything pending was discarded, under storing
    private int transmissionDiscards; // how many times the pending transmissions were, under storing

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
        Pending pending;
        lock (storing) pending = new Pending(rec, discards, transmissionDiscards);
        try
        {
            if (queue.TryAdd(pending)) return;
        }
        catch (InvalidOperationException)
        {
            // Shut down
        }

        Array.Clear(rec.Pcm, 0, rec.Length);
    }

    /// <summary>Drops every recording not yet stored, including one being encoded now.</summary>
    public void DiscardPending()
    {
        lock (storing) discards++;
        DiscardQueued(_ => true);
    }

    /// <summary>Drops the transmissions not yet stored, including one being encoded now, and keeps the line calls.</summary>
    public void DiscardPendingTransmissions()
    {
        lock (storing) transmissionDiscards++;
        DiscardQueued(r => r.FrequencyHz != 0);
    }

    private void DiscardQueued(Predicate<RawRecording> which)
    {
        var kept = new List<Pending>();
        while (queue.TryTake(out var pending))
        {
            if (which(pending.Recording)) Array.Clear(pending.Recording.Pcm, 0, pending.Recording.Length);
            else kept.Add(pending);
        }
        foreach (var pending in kept)
        {
            // Shut down: nothing more is stored
            if (queue.IsAddingCompleted) Array.Clear(pending.Recording.Pcm, 0, pending.Recording.Length);
            else queue.TryAdd(pending);
        }
    }

    private void Run()
    {
        foreach (var pending in queue.GetConsumingEnumerable())
        {
            var rec = pending.Recording;
            try { Process(pending); }
            catch (Exception ex) { logger.LogWarning("finalize failed: {Error}", ex.GetType().Name); }
            finally { Array.Clear(rec.Pcm, 0, rec.Length); }
        }
    }

    // Under storing: it was discarded after it was queued
    private bool Discarded(Pending pending) =>
        pending.Discards != discards
        || (pending.Recording.FrequencyHz != 0 && pending.TransmissionDiscards != transmissionDiscards);

    private void Process(Pending pending)
    {
        var rec = pending.Recording;
        if (rec.IsSilent)
        {
            // A line call nobody spoke on: a log entry, no audio.
            lock (storing)
            {
                if (Discarded(pending)) return;
                store.Add(new Clip(store.NextId(), rec.StartUtc, rec.EndUtc, rec.FrequencyHz, rec.Line,
                                   ParticipantsOf(rec), false, new List<byte[]>(), 0, rec.IsOwn, isSilent: true));
            }
            return;
        }
        double rms = Rms(rec.Pcm, rec.Length);
        // Your own transmissions are kept however quiet: PTT held on a transmit frequency is a transmission.
        if (rms < SilenceRms && !rec.IsOwn) return;

        // A louder copy is kept already: not worth encoding
        if (LouderCopy(rec, rms, out _)) return;

        // Encoded outside the lock, which a disconnect waits on
        var frames = OpusCodec.Encode(rec.Pcm, rec.Length);
        var speechLevel = AudioLevel.Speech(rec.Pcm, rec.Length);
        lock (storing)
        {
            if (Discarded(pending) || LouderCopy(rec, rms, out var quieter))
            {
                foreach (var frame in frames) Array.Clear(frame, 0, frame.Length);
                return;
            }

            if (quieter is not null)
            {
                store.Remove(quieter);
                rmsById.Remove(quieter.Id);
            }

            var clip = new Clip(store.NextId(), rec.StartUtc, rec.EndUtc, rec.FrequencyHz, rec.Line,
                                ParticipantsOf(rec), rec.Blocked, frames, rec.Length, rec.IsOwn,
                                blockedWhileTransmitting: rec.BlockedWhileTransmitting);
            clip.SpeechLevel = speechLevel;
            rmsById[clip.Id] = rms;
            store.Add(clip);
        }
        foreach (var id in rmsById.Keys.ToList())
        {
            if (!store.Contains(id)) rmsById.Remove(id);
        }
    }

    /// <summary>
    /// Whether a louder copy of this transmission, picked up by another receiver, is kept already. If not,
    /// <paramref name="quieter"/> is a quieter copy that this one replaces, if there is one.
    /// </summary>
    /// <remarks>Line calls come from one stream per controller, so they never have copies.</remarks>
    private bool LouderCopy(RawRecording rec, double rms, out Clip? quieter)
    {
        quieter = null;
        if (rec.FrequencyHz == 0 || rec.IsOwn) return false;
        foreach (var existing in store.Snapshot())
        {
            if (existing.FrequencyHz != rec.FrequencyHz || existing.IsOwn) continue;
            bool overlaps = existing.StartUtc < rec.EndUtc && rec.StartUtc < existing.EndUtc;
            if (!overlaps || !existing.FrequencyCallsigns.Intersect(rec.Callsigns).Any()) continue;
            rmsById.TryGetValue(existing.Id, out var existingRms);
            if (existingRms >= rms) return true;
            quieter = existing;
            return false;
        }
        return false;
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

    // A recording queued, with how many discards there had been when it was
    private sealed record Pending(RawRecording Recording, int Discards, int TransmissionDiscards);
}
