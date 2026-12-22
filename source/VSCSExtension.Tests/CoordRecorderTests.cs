using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Playback.Audio;
using VSCSExtension.Core.Playback.Messages;
using static VSCSExtension.Tests.SyntheticAudio;

namespace VSCSExtension.Tests;

/// <summary>
/// Pins how line audio is cut into utterances today. vatSys streams an open line all the time (an open mic), so speech
/// is found by its level against each controller's own noise.
/// </summary>
public sealed class CoordRecorderTests
{
    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero));
    readonly RecordingSink _sink = new();
    readonly ImmediateMessageBus _bus = new();
    readonly CoordRecorder _recorder;

    public CoordRecorderTests()
    {
        _recorder = new CoordRecorder(_sink, _bus, _time);
    }

    DateTime Now => _time.GetUtcNow().UtcDateTime;

    // A controller's line audio, block by block, as vatSys's Mumble client decodes it
    void Line(string user, float[] audio, bool own = false)
    {
        var pcm = Pcm16(audio);
        for (var at = 0; at < pcm.Length; at += Block * 2)
        {
            _recorder.Feed(user, pcm, at, Math.Min(Block * 2, pcm.Length - at), own);
            _time.Advance(TimeSpan.FromMilliseconds(10));
        }
    }

    [Fact]
    public void AnUtterance_Keeps300msBefore_And250msAfter()
    {
        Line("SAN", Noise(1));
        var spoke = Now;
        Line("SAN", Tone(1, amplitude: 0.2).Then(Noise(2)));

        var recording = _sink.Recordings.ShouldHaveSingleItem();
        // 30 ms of the speech is heard before it counts as speech: those are in the 300 ms before
        recording.Pcm.Length.ShouldBe(Samples(0.28 + 1 + 0.25));
        recording.StartUtc.ShouldBe(spoke - TimeSpan.FromSeconds(0.28));
        recording.EndUtc.ShouldBe(recording.StartUtc + TimeSpan.FromSeconds(1.53));
        recording.Callsigns.ShouldBe(["SAN"]);
        recording.FrequencyHz.ShouldBe(0u);
        recording.IsOwn.ShouldBeFalse();
        AudioLevel.Speech(recording.Pcm).ShouldBe(0.2 / Math.Sqrt(2), 0.01);
    }

    [Fact]
    public void SpeechShorterThan300ms_IsNotKept()
    {
        Line("SAN", Noise(1).Then(Tone(0.2, amplitude: 0.2), Noise(2)));

        _sink.Recordings.ShouldBeEmpty();
    }

    [Fact]
    public void QuietSpeech_UnderTheAbsoluteFloor_IsNotSpeech()
    {
        Line("SAN", Noise(1, amplitude: 0.0001).Then(Tone(1, amplitude: 0.006), Noise(2, amplitude: 0.0001)));

        _sink.Recordings.ShouldBeEmpty();
    }

    [Fact]
    public void EachController_IsTheirOwnStream()
    {
        var san = Noise(1).Then(Tone(1, amplitude: 0.2), Noise(3));
        var you = Noise(2).Then(Tone(1, amplitude: 0.2), Noise(2));
        var pcmSan = Pcm16(san);
        var pcmYou = Pcm16(you);
        for (var at = 0; at < pcmSan.Length; at += Block * 2)
        {
            _recorder.Feed("SAN", pcmSan, at, Block * 2, own: false);
            _recorder.Feed("ML-BIK_CTR", pcmYou, at, Block * 2, own: true);
            _time.Advance(TimeSpan.FromMilliseconds(10));
        }

        _sink.Recordings.Select(r => (r.Callsigns.Single(), r.IsOwn)).ShouldBe([("SAN", false), ("ML-BIK_CTR", true)]);
    }

    [Fact]
    public void WhenAStreamStops_ItsUtteranceEnds_AndTheLineAudioEnds()
    {
        var ended = 0;
        _bus.Subscribe<LineAudioEnded>(_ => ended++);
        Line("SAN", Noise(1).Then(Tone(1, amplitude: 0.2)));
        _time.Advance(CoordRecorder.StreamTimeout);
        _recorder.Tick();

        // Nothing after the speech to trim
        _sink.Recordings.ShouldHaveSingleItem().Pcm.Length.ShouldBe(Samples(0.28 + 1));
        ended.ShouldBe(1);
    }

    [Fact]
    public void SpeechStarting_IsPublished_ForEachUtterance()
    {
        var started = new List<string>();
        _bus.Subscribe<LineSpeechStarted>(m => started.Add(m.Callsign));

        Line("SAN", Noise(1).Then(Tone(1, amplitude: 0.2), Noise(2), Tone(1, amplitude: 0.2), Noise(2)));

        started.ShouldBe(["SAN", "SAN"]);
        _sink.Recordings.Count.ShouldBe(2);
    }

    [Fact]
    public void AReset_DropsWhatIsBeingSaid()
    {
        Line("SAN", Noise(1).Then(Tone(0.5, amplitude: 0.2)));
        _recorder.Reset();
        _time.Advance(CoordRecorder.StreamTimeout);
        _recorder.Tick();

        _sink.Recordings.ShouldBeEmpty();
    }
}
