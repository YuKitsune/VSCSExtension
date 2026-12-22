using Shouldly;
using VSCSExtension.Core.Capture;
using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.AudioProcessing;
using static VSCSExtension.Tests.SyntheticAudio;

namespace VSCSExtension.Tests;

/// <summary>
/// How line audio is cut into utterances. vatSys streams an open line all the time (an open mic), so speech is found by
/// its level against each controller's own noise.
/// </summary>
public sealed class VoiceSegmenterTests
{
    readonly CaptureHarness _capture = new();
    readonly List<RawRecording> _utterances = [];
    readonly VoiceSegmenter _segmenter;

    public VoiceSegmenterTests()
    {
        _segmenter = new VoiceSegmenter("SAN", own: false, _capture.Bus, _utterances.Add);
    }

    DateTime Now => _capture.Now;

    // A controller's line audio, block by block, as vatSys's Mumble client decodes it
    void Line(float[] audio)
    {
        var pcm = Pcm16(audio);
        var samples = new short[Block];
        for (var at = 0; at < pcm.Length; at += Block * 2)
        {
            var count = CaptureFormat.FromPcm16(pcm, at, Math.Min(Block * 2, pcm.Length - at), samples);
            _segmenter.Audio(samples, count, Now);
            _capture.Time.Advance(TimeSpan.FromMilliseconds(10));
        }
    }

    [Fact]
    public void AnUtterance_Keeps300msBefore_And250msAfter()
    {
        Line(Noise(1));
        var spoke = Now;
        Line(Tone(1, amplitude: 0.2).Then(Noise(2)));

        var utterance = _utterances.ShouldHaveSingleItem();
        // 30 ms of the speech is heard before it counts as speech: those are in the 300 ms before
        utterance.Pcm.Length.ShouldBe(Samples(0.28 + 1 + 0.25));
        utterance.StartUtc.ShouldBe(spoke - TimeSpan.FromSeconds(0.28));
        utterance.EndUtc.ShouldBe(utterance.StartUtc + TimeSpan.FromSeconds(1.53));
        utterance.Callsigns.ShouldBe(["SAN"]);
        utterance.FrequencyHz.ShouldBe(0u);
        utterance.IsOwn.ShouldBeFalse();
        AudioLevel.Speech(utterance.Pcm).ShouldBe(0.2 / Math.Sqrt(2), 0.01);
    }

    [Fact]
    public void SpeechShorterThan300ms_IsNotKept()
    {
        Line(Noise(1).Then(Tone(0.2, amplitude: 0.2), Noise(2)));

        _utterances.ShouldBeEmpty();
    }

    [Fact]
    public void QuietSpeech_UnderTheAbsoluteFloor_IsNotSpeech()
    {
        Line(Noise(1, amplitude: 0.0001).Then(Tone(1, amplitude: 0.006), Noise(2, amplitude: 0.0001)));

        _utterances.ShouldBeEmpty();
    }

    [Fact]
    public void SpeechStarting_IsPublished_ForEachUtterance()
    {
        var started = new List<string>();
        _capture.Bus.Subscribe<LineSpeechStarted>(m => started.Add(m.Callsign));

        Line(Noise(1).Then(Tone(1, amplitude: 0.2), Noise(2), Tone(1, amplitude: 0.2), Noise(2)));

        started.ShouldBe(["SAN", "SAN"]);
        _utterances.Count.ShouldBe(2);
    }

    [Fact]
    public void Finishing_EndsTheUtterance_WithNothingAfterTheSpeechToTrim()
    {
        Line(Noise(1).Then(Tone(1, amplitude: 0.2)));
        _segmenter.Finish(Now);

        _utterances.ShouldHaveSingleItem().Pcm.Length.ShouldBe(Samples(0.28 + 1));
    }

    [Fact]
    public void Discarding_DropsWhatIsBeingSaid()
    {
        Line(Noise(1).Then(Tone(0.5, amplitude: 0.2)));
        _segmenter.Discard();
        _segmenter.Finish(Now);

        _utterances.ShouldBeEmpty();
    }

    // ------------------------------------------------------------------ the streams, in capture

    static readonly SourceId San = SourceId.RemoteLine("SAN");

    [Fact]
    public void EachController_IsTheirOwnStream_AndTheControllersOwnIsTheirs()
    {
        _capture.Context();
        _capture.Play(
            (San, Noise(1).Then(Tone(1, amplitude: 0.2), Noise(3))),
            (SourceId.OwnLine, Noise(2).Then(Tone(1, amplitude: 0.2), Noise(2))));
        _capture.Advance(TimeSpan.FromSeconds(10));

        // One line call, with both of them speaking: nobody's line was on it, so it is with who spoke
        var call = _capture.Recordings.ShouldHaveSingleItem();
        call.Participants.ShouldBe([new CallParticipant("SAN")]);
        call.IsOwn.ShouldBeFalse();
        call.StartUtc.ShouldBe(_capture.Time.Start.UtcDateTime + TimeSpan.FromSeconds(1 - 0.28));
    }

    [Fact]
    public void WhenAStreamStops_ItsUtteranceEnds_AndTheLineAudioEnds()
    {
        _capture.Play((San, Noise(1).Then(Tone(1, amplitude: 0.2))));
        var arriving = _capture.Published.OfType<LineAudioStarted>().Count();
        _capture.Advance(VoiceSegmenter.StreamTimeout + TimeSpan.FromMilliseconds(100));

        arriving.ShouldBe(1);
        _capture.Published.OfType<LineAudioEnded>().Count().ShouldBe(1);
        _capture.Advance(TimeSpan.FromSeconds(10));
        _capture.Recordings.ShouldHaveSingleItem().SampleCount.ShouldBe(Samples(0.28 + 1));
    }

    [Fact]
    public void WhenAStreamGoes_WhatIsBeingSaidIsDropped()
    {
        _capture.Play((San, Noise(1).Then(Tone(0.5, amplitude: 0.2))));
        _capture.Capture.Gone(San);
        _capture.Advance(TimeSpan.FromSeconds(10));

        _capture.Recordings.ShouldBeEmpty();
        _capture.Published.OfType<LineAudioEnded>().Count().ShouldBe(1);
    }
}
