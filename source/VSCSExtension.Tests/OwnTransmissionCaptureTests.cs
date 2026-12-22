using Shouldly;
using VSCSExtension.Core.Capture;
using VSCSExtension.Core.Capture.Messages;
using static VSCSExtension.Tests.SyntheticAudio;

namespace VSCSExtension.Tests;

/// <summary>
/// How the controller's own transmissions are captured: <see cref="OwnVoiceInput"/> gates the microphone by push to talk,
/// and each press is one recording, however quiet.
/// </summary>
public sealed class OwnTransmissionCaptureTests
{
    const uint Bik = 124_400_000;
    const uint Wol = 125_000_000;

    readonly CaptureHarness _capture = new();
    readonly FakeMicrophone _microphone = new();
    readonly OwnVoiceInput _input;

    public OwnTransmissionCaptureTests()
    {
        _input = new OwnVoiceInput(_capture.Capture, _microphone);
        TransmitOn(Bik, Wol);
    }

    sealed class FakeMicrophone : IMicrophone
    {
        public bool SendingOnFrequency { get; set; }

        public float GainDb { get; set; }
    }

    DateTime Now => _capture.Now;

    void TransmitOn(params uint[] frequencies) =>
        _capture.Capture.Context(new CaptureContext("ML-BIK_CTR", "BIK", frequencies, []));

    // The microphone's audio, block by block, as vatSys captures it
    void Speak(float[] audio)
    {
        var pcm = Pcm16(audio);
        for (var at = 0; at < pcm.Length; at += Block * 2)
        {
            _input.Feed(pcm, at, Math.Min(Block * 2, pcm.Length - at));
            _capture.Advance(TimeSpan.FromMilliseconds(10));
        }
    }

    void Press() => _microphone.SendingOnFrequency = true;

    void Release()
    {
        _microphone.SendingOnFrequency = false;
        _input.Tick();
    }

    [Fact]
    public void APress_IsOneRecording_OnEveryFrequencyTransmittedOn()
    {
        var pressed = Now;
        Press();
        Speak(Tone(1, amplitude: 0.25));
        Release();

        var recording = _capture.Recordings.ShouldHaveSingleItem();
        recording.SampleCount.ShouldBe(Samples(1));
        recording.StartUtc.ShouldBe(pressed);
        recording.EndUtc.ShouldBe(pressed + TimeSpan.FromSeconds(1));
        recording.IsOwn.ShouldBeTrue();
        recording.FrequencyHz.ShouldBe(Bik);
        recording.Participants.ShouldBe([
            new FrequencyParticipant("ML-BIK_CTR", "BIK", Bik),
            new FrequencyParticipant("ML-BIK_CTR", "BIK", Wol),
        ]);
        recording.SpeechLevel.ShouldBe(0.25 / Math.Sqrt(2), 0.01);
        recording.Frames.Count.ShouldBe(50);
    }

    [Fact]
    public void Silence_IsKept_ThereIsNoGate()
    {
        Press();
        Speak(Silence(0.5));
        Release();

        _capture.Recordings.ShouldHaveSingleItem().SampleCount.ShouldBe(Samples(0.5));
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

        _capture.Recordings.Count.ShouldBe(2);
    }

    [Fact]
    public void APress_WithNoFrequencyToTransmitOn_RecordsNothing_UntilItIsReleased()
    {
        TransmitOn();
        Press();
        Speak(Tone(0.5));
        TransmitOn(Bik);
        Speak(Tone(0.5));
        Release();

        _capture.Recordings.ShouldBeEmpty();
    }

    [Fact]
    public void WhenTheMicrophoneStops_TheRecordingEnds()
    {
        Press();
        Speak(Tone(0.5));
        _capture.Advance(GatedSegmenter.StreamTimeout + TimeSpan.FromMilliseconds(100));

        _capture.Recordings.ShouldHaveSingleItem().SampleCount.ShouldBe(Samples(0.5));
    }

    [Fact]
    public void TheMicrophonesGain_IsApplied_AsAfvSendsIt()
    {
        _microphone.GainDb = 6;
        Press();
        Speak(Tone(1, amplitude: 0.1));
        Release();

        _capture.Recordings.Single().SpeechLevel.ShouldBe(0.1 * Math.Pow(10, 6 / 20.0) / Math.Sqrt(2), 0.01);
    }

    [Fact]
    public void WhenTheSourceGoes_WhatWasSaidIsDropped_AndTheRestOfThePressIsANewRecording()
    {
        Press();
        Speak(Tone(0.5));
        _capture.Capture.Gone(SourceId.OwnFrequency);
        Speak(Tone(0.3));
        Release();

        _capture.Recordings.ShouldHaveSingleItem().SampleCount.ShouldBe(Samples(0.3));
    }

    [Fact]
    public void AnAfvDisconnect_DropsWhatIsBeingSaid()
    {
        Press();
        Speak(Tone(0.5));
        _capture.Capture.Wipe(WipeKind.Transmissions);
        Release();

        _capture.Recordings.ShouldBeEmpty();
    }
}
