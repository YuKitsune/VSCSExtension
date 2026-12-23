using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using VSCSExtension.Core.Capture;
using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.AudioProcessing;

namespace VSCSExtension.Tests;

/// <summary>Audio made up for the tests: tones for speech, low noise for a line's open mic, and silence.</summary>
static class SyntheticAudio
{
    /// <summary>10 ms, the block the recorders are fed in.</summary>
    public const int Block = AudioFormat.SampleRate / 100;

    public static int Samples(double seconds) => (int)Math.Round(seconds * AudioFormat.SampleRate);

    /// <summary>A 1 kHz tone at <paramref name="amplitude"/> (real level: 1 is full scale).</summary>
    public static float[] Tone(double seconds, double amplitude = 0.5)
    {
        var samples = new float[Samples(seconds)];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (float)(amplitude * Math.Sin(2 * Math.PI * 1000 * i / AudioFormat.SampleRate));
        }

        return samples;
    }

    public static float[] Silence(double seconds) => new float[Samples(seconds)];

    /// <summary>Steady noise at about <paramref name="amplitude"/>, the same every time.</summary>
    public static float[] Noise(double seconds, double amplitude = 0.001)
    {
        var random = new Random(1);
        var samples = new float[Samples(seconds)];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (float)(amplitude * (random.NextDouble() * 2 - 1));
        }

        return samples;
    }

    /// <summary>16-bit little-endian PCM, as vatSys's microphones and Mumble give it.</summary>
    public static byte[] Pcm16(float[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++)
        {
            var v = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, Math.Round(samples[i] * short.MaxValue)));
            bytes[2 * i] = (byte)v;
            bytes[2 * i + 1] = (byte)(v >> 8);
        }

        return bytes;
    }

    /// <summary>Stored audio (headroom-scaled, as the recorders keep it) of <paramref name="samples"/>.</summary>
    public static PcmBuffer Stored(float[] samples)
    {
        var pcm = new short[samples.Length];
        for (var i = 0; i < pcm.Length; i++)
        {
            pcm[i] = (short)(samples[i] / AudioFormat.StorageHeadroom * short.MaxValue);
        }

        return PcmBuffer.From(pcm);
    }

    public static float[] Then(this float[] first, params float[][] rest) => [.. first, .. rest.SelectMany(r => r)];
}

/// <summary>
/// Capture as the taps drive it: a <see cref="CaptureProcessor"/> on a fake clock, fed in 10 ms blocks, keeping what it
/// publishes.
/// </summary>
sealed class CaptureHarness
{
    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero));
    public ImmediateMessageBus Bus { get; } = new();
    public CaptureProcessor Capture { get; }
    public List<CapturedRecording> Recordings { get; } = [];
    public List<object> Published { get; } = [];

    public CaptureHarness()
    {
        Capture = new CaptureProcessor(Bus, Time, NullLogger.Instance);
        Bus.Subscribe<RecordingCaptured>(m => Recordings.Add(m.Recording));
        Bus.Subscribe<IncomingTransmissionStarted>(Published.Add);
        Bus.Subscribe<IncomingTransmissionEnded>(Published.Add);
        Bus.Subscribe<LineAudioStarted>(Published.Add);
        Bus.Subscribe<LineAudioEnded>(Published.Add);
        Bus.Subscribe<LineSpeechStarted>(Published.Add);
        Bus.Subscribe<CaptureWiped>(Published.Add);
    }

    public DateTime Now => Time.GetUtcNow().UtcDateTime;

    /// <summary>What the controller and their lines are.</summary>
    public void Context(params CallLine[] lines) => Capture.Context(new CaptureContext("ML-BIK_CTR", "BIK", [124_400_000], lines));

    /// <summary>
    /// Each source's audio side by side, 10 ms at a time, as the taps write it: receivers as AFV's mix, lines as PCM.
    /// Ticks every 100 ms, as the pipeline does.
    /// </summary>
    public void Play(params (SourceId Source, float[] Audio)[] streams)
    {
        var length = streams.Max(s => s.Audio.Length);
        var samples = new short[SyntheticAudio.Block];
        for (var at = 0; at < length; at += SyntheticAudio.Block)
        {
            foreach (var (source, audio) in streams)
            {
                if (at >= audio.Length)
                {
                    continue;
                }

                var count = Math.Min(SyntheticAudio.Block, audio.Length - at);
                if (source.Kind == SourceKind.Receiver)
                {
                    CaptureFormat.FromMix(audio, at, count, samples);
                }
                else
                {
                    CaptureFormat.FromPcm16(SyntheticAudio.Pcm16(audio[at..(at + count)]), 0, count * 2, samples);
                }

                Capture.Audio(source, samples, count);
            }

            Advance(TimeSpan.FromMilliseconds(10));
        }
    }

    /// <summary>Lets time pass, ticking every 100 ms.</summary>
    public void Advance(TimeSpan by)
    {
        var until = Now + by;
        while (Now < until)
        {
            var step = TimeSpan.FromMilliseconds(10) < until - Now ? TimeSpan.FromMilliseconds(10) : until - Now;
            Time.Advance(step);
            if (Now.Ticks / TimeSpan.TicksPerMillisecond % 100 == 0)
            {
                Capture.Tick();
            }
        }
    }
}
