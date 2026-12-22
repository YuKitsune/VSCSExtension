using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Playback.Audio;
using VSCSExtension.Core.Radio;
using static VSCSExtension.Tests.SyntheticAudio;

namespace VSCSExtension.Tests;

/// <summary>Pins how the controller's own transmissions are recorded today: one recording per press, no gate.</summary>
public sealed class OwnTxRecorderTests
{
    const uint Bik = 124_400_000;
    const uint Wol = 125_000_000;

    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero));
    readonly RecordingSink _sink = new();
    readonly FakeMicrophone _microphone = new();
    readonly FakeRadioProvider _radio = new();
    readonly OwnTxRecorder _recorder;

    public OwnTxRecorderTests()
    {
        _radio.Stations.Add(new RadioStation("bik", "BIK", Bik, true, true, false, []));
        _radio.Stations.Add(new RadioStation("wol", "WOL", Wol, true, true, false, []));
        _radio.Stations.Add(new RadioStation("ml", "ML", 128_400_000, true, false, false, []));
        var session = new FakeSessionProvider { Session = new(true, "ML-BIK_CTR", CanTransmit: true, PositionId: "BIK") };
        _recorder = new OwnTxRecorder(_sink, _microphone, _radio, session, _time);
    }

    sealed class FakeMicrophone : IMicrophone
    {
        public bool SendingOnFrequency { get; set; }

        public float GainDb { get; set; }
    }

    DateTime Now => _time.GetUtcNow().UtcDateTime;

    // The microphone's audio, block by block, as vatSys captures it
    void Speak(float[] audio)
    {
        var pcm = Pcm16(audio);
        for (var at = 0; at < pcm.Length; at += Block * 2)
        {
            _recorder.Feed(pcm, at, Math.Min(Block * 2, pcm.Length - at));
            _time.Advance(TimeSpan.FromMilliseconds(10));
        }
    }

    void Press() => _microphone.SendingOnFrequency = true;

    void Release()
    {
        _microphone.SendingOnFrequency = false;
        Speak(Silence(0.01));
    }

    [Fact]
    public void APress_IsOneRecording_OnEveryFrequencyTransmittedOn()
    {
        var pressed = Now;
        Press();
        Speak(Tone(1, amplitude: 0.25));
        Release();

        var recording = _sink.Recordings.ShouldHaveSingleItem();
        recording.Pcm.Length.ShouldBe(Samples(1));
        recording.StartUtc.ShouldBe(pressed);
        recording.EndUtc.ShouldBe(pressed + TimeSpan.FromSeconds(1));
        recording.IsOwn.ShouldBeTrue();
        recording.FrequencyHz.ShouldBe(Bik);
        recording.Callsigns.ShouldBe(["ML-BIK_CTR"]);
        recording.Participants.ShouldBe([
            new FrequencyParticipant("ML-BIK_CTR", "BIK", Bik),
            new FrequencyParticipant("ML-BIK_CTR", "BIK", Wol),
        ]);
        AudioLevel.Speech(recording.Pcm).ShouldBe(0.25 / Math.Sqrt(2), 0.01);
    }

    [Fact]
    public void Silence_IsKept_ThereIsNoGate()
    {
        Press();
        Speak(Silence(0.5));
        Release();

        _sink.Recordings.ShouldHaveSingleItem().Pcm.Length.ShouldBe(Samples(0.5));
    }

    [Fact]
    public void EachPress_IsItsOwnRecording()
    {
        Press();
        Speak(Tone(0.5));
        Release();
        Speak(Silence(0.2));
        Press();
        Speak(Tone(0.5));
        Release();

        _sink.Recordings.Count.ShouldBe(2);
    }

    [Fact]
    public void APress_WithNoFrequencyToTransmitOn_RecordsNothing_UntilItIsReleased()
    {
        foreach (var station in _radio.Stations.ToList())
        {
            _radio.Stations.Remove(station);
            _radio.Stations.Add(station with { Transmit = false });
        }

        Press();
        Speak(Tone(0.5));
        _radio.Stations.Add(new RadioStation("bik2", "BIK", Bik, true, true, false, []));
        Speak(Tone(0.5));
        Release();

        _sink.Recordings.ShouldBeEmpty();
    }

    [Fact]
    public void WhenTheMicrophoneStops_TheRecordingEnds()
    {
        Press();
        Speak(Tone(0.5));
        _time.Advance(OwnTxRecorder.StreamTimeout + TimeSpan.FromMilliseconds(10));
        _recorder.Tick();

        _sink.Recordings.ShouldHaveSingleItem().Pcm.Length.ShouldBe(Samples(0.5));
    }

    [Fact]
    public void TheMicrophonesGain_IsApplied_AsAfvSendsIt()
    {
        _microphone.GainDb = 6;
        Press();
        Speak(Tone(1, amplitude: 0.1));
        Release();

        AudioLevel.Speech(_sink.Recordings.Single().Pcm).ShouldBe(0.1 * Math.Pow(10, 6 / 20.0) / Math.Sqrt(2), 0.01);
    }

    [Fact]
    public void AReset_DropsWhatWasSaid_AndTheRestOfThePressIsANewRecording()
    {
        Press();
        Speak(Tone(0.5));
        _recorder.Reset();
        Speak(Tone(0.3));
        Release();

        _sink.Recordings.ShouldHaveSingleItem().Pcm.Length.ShouldBe(Samples(0.3));
    }
}
