using Shouldly;
using VSCSExtension.Core.Playback.Audio;

using VSCSExtension.Core.AudioProcessing;

namespace VSCSExtension.Tests;

public class PcmBufferTests
{
    static short[] Ramp(int length) => Enumerable.Range(0, length).Select(i => (short)(i % 30000 + 1)).ToArray();

    [Fact]
    public void Samples_AddedOneAtATimeOrTogether_ReadBackTheSame()
    {
        var samples = Ramp(PcmBuffer.ChunkSize * 2 + 123);
        var together = new PcmBuffer();
        together.Add(samples, 0, 100);
        together.Add(samples, 100, samples.Length - 100);
        var singly = new PcmBuffer();
        foreach (var sample in samples)
        {
            singly.Add(sample);
        }

        together.Length.ShouldBe(samples.Length);
        singly.Length.ShouldBe(samples.Length);
        for (var i = 0; i < samples.Length; i++)
        {
            together[i].ShouldBe(samples[i]);
            singly[i].ShouldBe(samples[i]);
        }
    }

    [Fact]
    public void Truncating_ClearsWhatIsCut_SoSilenceAddedAfterIsSilent()
    {
        var buffer = PcmBuffer.From(Ramp(PcmBuffer.ChunkSize + 500));

        buffer.Truncate(PcmBuffer.ChunkSize - 10);
        buffer.AddSilence(1000);

        buffer.Length.ShouldBe(PcmBuffer.ChunkSize + 990);
        buffer[PcmBuffer.ChunkSize - 11].ShouldNotBe((short)0);
        for (var i = PcmBuffer.ChunkSize - 10; i < buffer.Length; i++)
        {
            buffer[i].ShouldBe((short)0);
        }
    }

    [Fact]
    public void AClearedBuffer_LeavesNothingInTheChunksItGivesBack()
    {
        PcmBuffer.From(Ramp(PcmBuffer.ChunkSize * 3)).Clear();

        // New buffers reuse the chunks given back
        var reused = new PcmBuffer();
        reused.AddSilence(PcmBuffer.ChunkSize * 3);
        for (var i = 0; i < reused.Length; i++)
        {
            reused[i].ShouldBe((short)0);
        }
    }
}
