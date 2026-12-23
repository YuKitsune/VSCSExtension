using System;
using System.Collections.Generic;
using System.Linq;

using VSCSExtension.Core.AudioProcessing;

using VSCSExtension.Core.Capture.Messages;

namespace VSCSExtension.Core.Playback.Audio;

/// <summary>
/// One recording (a transmission, or a line call), held only in memory as Opus frames.
/// </summary>
public sealed class Clip : IOpusFrames
{
    readonly object sync = new object(); // the frames are wiped, or one is read, at a time
    List<byte[]>? frames;

    public Clip(long id, DateTime startUtc, DateTime endUtc, uint frequencyHz, string? line,
                IReadOnlyList<Participant> participants, bool blocked, List<byte[]> frames, int sampleCount, bool isOwn = false,
                bool isSilent = false, bool blockedWhileTransmitting = false)
    {
        BlockedWhileTransmitting = blockedWhileTransmitting;
        IsSilent = isSilent;
        IsOwn = isOwn;
        Id = id;
        StartUtc = startUtc;
        EndUtc = endUtc;
        FrequencyHz = frequencyHz;
        Line = line;
        Participants = participants;
        Blocked = blocked;
        this.frames = frames;
        FrameCount = frames.Count;
        SampleCount = sampleCount;
        KeepFromUtc = endUtc;
    }

    public long Id { get; }
    public DateTime StartUtc { get; }
    public DateTime EndUtc { get; }
    public uint FrequencyHz { get; }
    /// <summary>For a line call: "Hotline" or "Coldline", if known.</summary>
    public string? Line { get; }
    public IReadOnlyList<Participant> Participants { get; }

    /// <summary>The callsigns heard on a transmission.</summary>
    public IEnumerable<string> FrequencyCallsigns =>
        Participants.OfType<FrequencyParticipant>().Select(p => p.Callsign).OfType<string>();

    /// <summary>More than one station was transmitting at once on this frequency.</summary>
    public bool Blocked { get; }

    /// <summary>Came in while you were transmitting: you and they blocked each other (you heard none of it live).</summary>
    public bool BlockedWhileTransmitting { get; }

    public int SampleCount { get; }

    /// <summary>How many 20 ms Opus frames it is stored as, at <see cref="OpusCodec.StoredRate"/>.</summary>
    public int FrameCount { get; }
    public TimeSpan Duration => TimeSpan.FromSeconds(SampleCount / (double)AudioFormat.SampleRate);
    public bool IsWiped
    {
        get { lock (sync)
            {
                return frames == null;
            }
        }
    }

    /// <summary>Your own voice: your transmission, or your side of a line.</summary>
    public bool IsOwn { get; }

    /// <summary>Made while AFK was on: kept until AFK is turned off (see <see cref="ClipStore.IsRetainingNew"/>).</summary>
    internal bool IsRetained { get; set; }

    /// <summary>When its keep time counts from: its end, or when AFK was turned off if it was retained.</summary>
    internal DateTime KeepFromUtc { get; set; }

    /// <summary>Speech level (real RMS, see <see cref="AudioLevel.Speech"/>); 0 when unknown.</summary>
    public double SpeechLevel { get; internal set; }

    /// <summary>A line call where nobody spoke: listed (who, when) but has no audio to play.</summary>
    public bool IsSilent { get; }

    /// <summary>Something to play: not silent and not yet wiped.</summary>
    public bool IsPlayable => !IsSilent && !IsWiped;

    /// <summary>A line call (hotline or coldline) rather than a transmission.</summary>
    public bool IsCoord => FrequencyHz == 0;

    /// <summary>
    /// Copies Opus frame <paramref name="index"/> into <paramref name="buffer"/>, at least <see cref="OpusCodec.MaxPacket"/>
    /// long, and returns its length; or returns -1 once it is wiped, as it may be while it plays.
    /// </summary>
    public int ReadFrame(int index, byte[] buffer)
    {
        lock (sync)
        {
            if (frames == null)
            {
                return -1;
            }

            var frame = frames[index];
            Buffer.BlockCopy(frame, 0, buffer, 0, frame.Length);
            return frame.Length;
        }
    }

    /// <summary>Overwrites the audio with zeros and drops it.</summary>
    public void Wipe()
    {
        lock (sync)
        {
            if (frames == null)
            {
                return;
            }

            foreach (var frame in frames)
            {
                Array.Clear(frame, 0, frame.Length);
            }

            frames.Clear();
            frames = null;
        }
    }
}
