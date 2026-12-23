using Shouldly;
using VSCSExtension.Core.AudioProcessing;

namespace VSCSExtension.Tests;

/// <summary>The speech detector, the tones, and the levels.</summary>
public sealed class AudioProcessingTests
{
    const int Block = 480; // 10 ms at 48 kHz

    // A 10 ms block of a 1 kHz sine at a real RMS of rms
    static short[] Sine(double rms)
    {
        var block = new short[Block];
        for (var i = 0; i < Block; i++)
        {
            block[i] = (short)(rms * Math.Sqrt(2) * 32768 * Math.Sin(2 * Math.PI * 1000 * i / 48000.0));
        }

        return block;
    }

    static SpeechDetector Detector() => new(absoluteRms: 0.005, floorRatio: 4);

    [Fact]
    public void Speech_IsWellAboveTheNoiseFloor()
    {
        var detector = Detector();
        var quiet = Sine(0.002);
        for (var i = 0; i < 50; i++)
        {
            detector.IsSpeech(quiet, Block).ShouldBeFalse();
        }

        detector.IsSpeech(Sine(0.1), Block).ShouldBeTrue();
    }

    [Fact]
    public void NothingQuieterThanTheAbsoluteLevel_IsSpeech_HoweverQuietTheFloor()
    {
        var detector = Detector();
        var silence = new short[Block];
        for (var i = 0; i < 50; i++)
        {
            detector.IsSpeech(silence, Block);
        }

        detector.IsSpeech(Sine(0.004), Block).ShouldBeFalse();
    }

    [Fact]
    public void ASteadyNoise_StopsCountingAsSpeech_AsTheFloorRisesToIt()
    {
        var detector = Detector();
        var silence = new short[Block];
        for (var i = 0; i < 50; i++)
        {
            detector.IsSpeech(silence, Block);
        }

        var hum = Sine(0.05);

        var first = detector.IsSpeech(hum, Block);
        for (var i = 0; i < 500; i++)
        {
            detector.IsSpeech(hum, Block); // 5 s
        }

        var later = detector.IsSpeech(hum, Block);

        first.ShouldBeTrue();
        later.ShouldBeFalse();
    }

    [Fact]
    public void ASequence_IsEachTone_ThenSilence_ThenTheNext()
    {
        var mono = Tones.Sequence([880, 1175], toneMs: 110, gapMs: 45, sampleRate: 48000);

        var tone = 48000 * 110 / 1000;
        var gap = 48000 * 45 / 1000;
        mono.Length.ShouldBe(2 * tone + gap);
        mono[tone..(tone + gap)].ShouldAllBe(s => s == 0);
        mono[..tone].Max().ShouldBeGreaterThan(0.3f);
        mono[(tone + gap)..].Max().ShouldBeGreaterThan(0.3f);
    }

    [Fact]
    public void Interleaving_CopiesEachSampleToEveryChannel_AtTheVolume_InRange()
    {
        var data = Tones.Interleave([0.5f, -2f], channels: 2, volume: 0.5f);

        data.ShouldBe([0.25f, 0.25f, -1f, -1f]);
    }

    [Fact]
    public void Levels_AreRealRms_AndGainsAreDecibels()
    {
        AudioLevel.Rms(Sine(0.1), Block).ShouldBe(0.1, 0.001);
        AudioLevel.Rms(new short[Block], 0).ShouldBe(0);
        AudioLevel.Gain(0).ShouldBe(1);
        AudioLevel.Gain(20).ShouldBe(10, 1e-9);
    }
}
