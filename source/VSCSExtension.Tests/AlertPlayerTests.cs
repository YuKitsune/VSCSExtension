using VSCSExtension.Core.Alerts.Messages;
using NAudio.Wave;
using Shouldly;
using VSCSExtension.Core.Alerts;

namespace VSCSExtension.Tests;

public class AlertPlayerTests
{
    [Theory]
    [InlineData(48000, 2)]
    [InlineData(44100, 1)]
    public void TheQuack_IsReadAtTheOutputsRate(int sampleRate, int channels)
    {
        var samples = AlertPlayer.Samples(AlertTone.Quack, sampleRate, channels);

        var seconds = samples.Length / (double)channels / sampleRate;
        seconds.ShouldBe(AlertPlayer.LengthOf(AlertTone.Quack).TotalSeconds, 0.01);
        seconds.ShouldBeGreaterThan(0);
        samples.Max(Math.Abs).ShouldBeGreaterThan(0.05f);
    }

    [Theory]
    [InlineData(AlertTone.Incoming)]
    [InlineData(AlertTone.Quack)]
    public void TheWav_HoldsTheTone(AlertTone tone)
    {
        var expected = AlertPlayer.Samples(tone, 48000, 2, 0.5f);

        using var wav = AlertPlayer.Wav(tone, 48000, 2, 0.5f);
        using var reader = new WaveFileReader(wav);

        reader.WaveFormat.ShouldBe(new WaveFormat(48000, 16, 2));
        var samples = new float[expected.Length + 100];
        var read = reader.ToSampleProvider().Read(samples, 0, samples.Length);
        read.ShouldBe(expected.Length);
        for (var i = 0; i < read; i += 997)
        {
            samples[i].ShouldBe(expected[i], 0.001f);
        }
    }
}
