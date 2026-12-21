using Shouldly;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Playback.Audio;

namespace VSCSExtension.Tests;

public class ClipTests
{
    static readonly List<byte[]> Tone = Encode(AudioFormat.SampleRate * 2);

    static List<byte[]> Encode(int samples)
    {
        var pcm = new short[samples];
        for (var i = 0; i < pcm.Length; i++) pcm[i] = (short)(8000 * Math.Sin(2 * Math.PI * 1000 * i / AudioFormat.SampleRate));
        return OpusCodec.Encode(pcm, pcm.Length);
    }

    static Clip Transmission() =>
        new(1, DateTime.UtcNow.AddSeconds(-2), DateTime.UtcNow, 118_500_000, null,
            [new FrequencyParticipant("QFA1", null, 118_500_000)], false,
            Tone.Select(frame => (byte[])frame.Clone()).ToList(), AudioFormat.SampleRate * 2);

    [Fact]
    public void Wiping_WhileItIsDecoded_DecodesItWholeOrNotAtAll()
    {
        for (var i = 0; i < 50; i++)
        {
            var clip = Transmission();
            using var started = new ManualResetEventSlim();
            var decoding = Task.Run(() =>
            {
                started.Set();
                return clip.Decode();
            });
            started.Wait();
            clip.Wipe();

            var pcm = decoding.GetAwaiter().GetResult();
            if (pcm is not null) pcm.Length.ShouldBe(AudioFormat.SampleRate * 2);
            clip.IsWiped.ShouldBeTrue();
        }
    }
}
