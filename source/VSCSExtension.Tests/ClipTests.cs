using Shouldly;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Playback.Audio;

using VSCSExtension.Core.AudioProcessing;

using VSCSExtension.Core.Capture.Messages;

namespace VSCSExtension.Tests;

public class ClipTests
{
    static readonly List<byte[]> Tone = Encode(AudioFormat.SampleRate * 2);

    static List<byte[]> Encode(int samples)
    {
        var pcm = new short[samples];
        for (var i = 0; i < pcm.Length; i++)
        {
            pcm[i] = (short)(8000 * Math.Sin(2 * Math.PI * 1000 * i / AudioFormat.SampleRate));
        }

        return OpusCodec.Encode(PcmBuffer.From(pcm));
    }

    static Clip Transmission() =>
        new(1, DateTime.UtcNow.AddSeconds(-2), DateTime.UtcNow, 118_500_000, null,
            [new FrequencyParticipant("QFA1", null, 118_500_000)], false,
            Tone.Select(frame => (byte[])frame.Clone()).ToList(), AudioFormat.SampleRate * 2);

    [Fact]
    public void Wiping_WhileItIsRead_ReadsEachFrameWholeOrNotAtAll()
    {
        for (var i = 0; i < 50; i++)
        {
            var clip = Transmission();
            using var started = new ManualResetEventSlim();
            var reading = Task.Run(() =>
            {
                started.Set();
                var buffer = new byte[OpusCodec.MaxPacket];
                var frames = new List<byte[]>();
                for (var f = 0; f < clip.FrameCount; f++)
                {
                    var length = clip.ReadFrame(f, buffer);
                    if (length < 0)
                    {
                        break;
                    }

                    frames.Add(buffer.Take(length).ToArray());
                }
                return frames;
            });
            started.Wait();
            clip.Wipe();

            var read = reading.GetAwaiter().GetResult();
            for (var f = 0; f < read.Count; f++)
            {
                read[f].ShouldBe(Tone[f]);
            }

            clip.IsWiped.ShouldBeTrue();
        }
    }
}
