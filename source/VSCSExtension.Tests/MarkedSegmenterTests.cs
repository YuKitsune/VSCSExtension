using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Capture;
using VSCSExtension.Core.AudioProcessing;
using static VSCSExtension.Tests.SyntheticAudio;

namespace VSCSExtension.Tests;

/// <summary>
/// How a receiver's audio is cut into transmissions: by AFV's speaker markers, with pre-roll and hangover.
/// </summary>
public sealed class MarkedSegmenterTests
{
    const uint Frequency = 118_500_000;

    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero));
    readonly List<RawRecording> _recordings = [];
    readonly short[] _block = new short[Block];
    readonly MarkedSegmenter _segmenter;
    bool _whileTransmitting;

    public MarkedSegmenterTests()
    {
        _segmenter = new MarkedSegmenter(new ImmediateMessageBus(), _recordings.Add);
    }

    DateTime Now => _time.GetUtcNow().UtcDateTime;

    // AFV says who is transmitting just before the block it is heard in
    void Receive(float[] audio, params string[] callsigns)
    {
        _segmenter.Speakers(callsigns, Frequency, _whileTransmitting, Now);
        Play(audio);
    }

    // The receiver's audio, block by block, as AFV's mixer reads it
    void Play(float[] audio)
    {
        for (var at = 0; at < audio.Length; at += Block)
        {
            var count = Math.Min(Block, audio.Length - at);
            CaptureFormat.FromMix(audio, at, count, _block);
            _segmenter.Audio(_block, count, Now);
            _time.Advance(TimeSpan.FromSeconds(count / (double)AudioFormat.SampleRate));
        }
    }

    [Fact]
    public void ATransmission_IsRecorded_With150msBefore_And350msAfter()
    {
        Play(Silence(0.5));
        var started = Now;
        Receive(Tone(1), "QFA1");
        Receive(Silence(0.5));

        var recording = _recordings.ShouldHaveSingleItem();
        recording.Pcm.Length.ShouldBe(Samples(0.15 + 1 + 0.35));
        recording.StartUtc.ShouldBe(started - TimeSpan.FromSeconds(0.15));
        (recording.EndUtc - recording.StartUtc).TotalSeconds.ShouldBe(1.5, 0.02);
        recording.FrequencyHz.ShouldBe(Frequency);
        recording.Callsigns.ShouldBe(["QFA1"]);
        recording.Blocked.ShouldBeFalse();
        recording.BlockedWhileTransmitting.ShouldBeFalse();
        recording.IsOwn.ShouldBeFalse();
        recording.Participants.ShouldBeNull();
    }

    [Fact]
    public void TheAudio_IsStoredWithHeadroom_AtTheLevelItWasHeard()
    {
        Receive(Tone(1, amplitude: 0.5), "QFA1");
        Receive(Silence(0.5));

        AudioLevel.Speech(_recordings.Single().Pcm).ShouldBe(0.5 / Math.Sqrt(2), 0.01);
    }

    [Fact]
    public void ATransmissionShorterThan250ms_IsNotKept()
    {
        Receive(Tone(0.2), "QFA1");
        Receive(Silence(0.5));

        _recordings.ShouldBeEmpty();
    }

    [Fact]
    public void TwoStationsAtOnce_AreBlocked()
    {
        Receive(Tone(0.5), "QFA1");
        Receive(Tone(0.5), "QFA1", "VOZ2");
        Receive(Silence(0.5));

        var recording = _recordings.ShouldHaveSingleItem();
        recording.Callsigns.ShouldBe(["QFA1", "VOZ2"]);
        recording.Blocked.ShouldBeTrue();
    }

    [Fact]
    public void AStationStartingWithinTheHangover_JoinsTheSameRecording_WithoutBlocking()
    {
        Receive(Tone(0.5), "QFA1");
        Receive(Silence(0.2));
        Receive(Tone(0.5), "VOZ2");
        Receive(Silence(0.5));

        var recording = _recordings.ShouldHaveSingleItem();
        recording.Callsigns.ShouldBe(["QFA1", "VOZ2"]);
        recording.Blocked.ShouldBeFalse();
    }

    [Fact]
    public void AStationStartingAfterTheHangover_IsANewRecording()
    {
        Receive(Tone(0.5), "QFA1");
        Receive(Silence(0.5));
        Receive(Tone(0.5), "VOZ2");
        Receive(Silence(0.5));

        _recordings.Select(r => r.Callsigns.Single()).ShouldBe(["QFA1", "VOZ2"]);
    }

    [Fact]
    public void HeardWhileTransmitting_IsMarked()
    {
        Receive(Tone(0.5), "QFA1");
        _whileTransmitting = true;
        Receive(Tone(0.1), "QFA1");
        Receive(Silence(0.5));

        _recordings.Single().BlockedWhileTransmitting.ShouldBeTrue();
    }

    [Fact]
    public void ATransmissionOver90Seconds_IsCutInTwo_AndCarriesOn()
    {
        Receive(Tone(95), "QFA1");
        Receive(Silence(0.5));

        _recordings.Count.ShouldBe(2);
        _recordings[0].Pcm.Length.ShouldBe(MarkedSegmenter.MaxClipSamples);
        _recordings[1].Callsigns.ShouldBe(["QFA1"]);
        _recordings[1].StartUtc.ShouldBe(_recordings[0].EndUtc, TimeSpan.FromMilliseconds(20));
        (_recordings[0].Pcm.Length + _recordings[1].Pcm.Length).ShouldBe(Samples(95 + 0.35));
    }

    [Fact]
    public void Discarding_DropsTheTransmission_AndTheNextIsRecorded()
    {
        Receive(Tone(0.5), "QFA1");
        _segmenter.Discard();
        Receive(Silence(0.5));
        var discarded = _recordings.ToList();
        Receive(Tone(0.5), "VOZ2");
        Receive(Silence(0.5));

        discarded.ShouldBeEmpty();
        _segmenter.Active.ShouldBeFalse();
        _recordings.ShouldHaveSingleItem().Callsigns.ShouldBe(["VOZ2"]);
    }
}
