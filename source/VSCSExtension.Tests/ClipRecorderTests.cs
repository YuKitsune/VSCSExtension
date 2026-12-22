using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Playback.Audio;
using static VSCSExtension.Tests.SyntheticAudio;

namespace VSCSExtension.Tests;

/// <summary>
/// Pins how a receiver's audio is cut into transmissions today (AFV's speaker markers, pre-roll, hangover), so that the
/// capture pipeline can be checked against it.
/// </summary>
public sealed class ClipRecorderTests
{
    const uint Frequency = 118_500_000;

    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero));
    readonly RecordingSink _sink = new();
    readonly ClipRecorder _recorder;

    public ClipRecorderTests()
    {
        _recorder = new ClipRecorder(_sink, new ImmediateMessageBus(), _time);
    }

    DateTime Now => _time.GetUtcNow().UtcDateTime;

    // AFV says who is transmitting just before the block it is heard in
    void Receive(float[] audio, params string[] callsigns)
    {
        _recorder.OnCallsignsChanged(callsigns, Frequency);
        Play(audio);
    }

    // The receiver's audio, block by block, as AFV's mixer reads it
    void Play(float[] audio)
    {
        for (var at = 0; at < audio.Length; at += Block)
        {
            var count = Math.Min(Block, audio.Length - at);
            _recorder.Process(audio, at, count);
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

        var recording = _sink.Recordings.ShouldHaveSingleItem();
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

        AudioLevel.Speech(_sink.Recordings.Single().Pcm).ShouldBe(0.5 / Math.Sqrt(2), 0.01);
    }

    [Fact]
    public void ATransmissionShorterThan250ms_IsNotKept()
    {
        Receive(Tone(0.2), "QFA1");
        Receive(Silence(0.5));

        _sink.Recordings.ShouldBeEmpty();
    }

    [Fact]
    public void TwoStationsAtOnce_AreBlocked()
    {
        Receive(Tone(0.5), "QFA1");
        Receive(Tone(0.5), "QFA1", "VOZ2");
        Receive(Silence(0.5));

        var recording = _sink.Recordings.ShouldHaveSingleItem();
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

        var recording = _sink.Recordings.ShouldHaveSingleItem();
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

        _sink.Recordings.Select(r => r.Callsigns.Single()).ShouldBe(["QFA1", "VOZ2"]);
    }

    [Fact]
    public void HeardWhileTransmitting_IsMarked()
    {
        Receive(Tone(0.5), "QFA1");
        _recorder.MarkBlockedWhileTransmitting();
        Receive(Silence(0.5));

        _sink.Recordings.Single().BlockedWhileTransmitting.ShouldBeTrue();
    }

    [Fact]
    public void ATransmissionOver90Seconds_IsCutInTwo_AndCarriesOn()
    {
        Receive(Tone(95), "QFA1");
        Receive(Silence(0.5));

        _sink.Recordings.Count.ShouldBe(2);
        _sink.Recordings[0].Pcm.Length.ShouldBe(ClipRecorder.MaxClipSamples);
        _sink.Recordings[1].Callsigns.ShouldBe(["QFA1"]);
        _sink.Recordings[1].StartUtc.ShouldBe(_sink.Recordings[0].EndUtc, TimeSpan.FromMilliseconds(20));
        (_sink.Recordings[0].Pcm.Length + _sink.Recordings[1].Pcm.Length).ShouldBe(Samples(95 + 0.35));
    }

    [Fact]
    public void AReset_DropsTheTransmission_AndTheNextIsRecorded()
    {
        Receive(Tone(0.5), "QFA1");
        _recorder.RequestReset();
        Receive(Tone(0.5), "QFA1");
        Receive(Silence(0.5));
        var afterReset = _sink.Recordings.ToList();
        Receive(Tone(0.5), "VOZ2");
        Receive(Silence(0.5));

        afterReset.ShouldBeEmpty();
        _sink.Recordings.ShouldHaveSingleItem().Callsigns.ShouldBe(["VOZ2"]);
    }
}
