using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NAudio.Wave;
using Shouldly;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Playback.Audio;

namespace VSCSExtension.Tests;

public class ReplayerTests
{
    const int Samples = AudioFormat.SampleRate / 5; // 0.2 s

    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 4, 0, 0, TimeSpan.Zero));
    readonly ClipStore _store;
    readonly Replayer _replayer;

    public ReplayerTests()
    {
        _store = new ClipStore(_time);
        _replayer = new Replayer(_store, NullLogger.Instance);
    }

    DateTime Now => _time.GetUtcNow().UtcDateTime;

    static List<byte[]> Tone()
    {
        var pcm = new short[Samples];
        for (var i = 0; i < pcm.Length; i++) pcm[i] = (short)(8000 * Math.Sin(2 * Math.PI * 1000 * i / AudioFormat.SampleRate));
        return OpusCodec.Encode(pcm, pcm.Length);
    }

    Clip Transmission()
    {
        var clip = new Clip(_store.NextId(), Now.AddSeconds(-1), Now, 118_500_000, null,
            [new FrequencyParticipant("QFA1", null, 118_500_000)], false, Tone(), Samples);
        _store.Add(clip);
        _time.Advance(TimeSpan.FromSeconds(1));
        return clip;
    }

    Clip LineCall()
    {
        var clip = new Clip(_store.NextId(), Now.AddSeconds(-1), Now, 0, "Coldline", [new CallParticipant("SAN")], false,
            Tone(), Samples);
        _store.Add(clip);
        _time.Advance(TimeSpan.FromSeconds(1));
        return clip;
    }

    static bool Hears(ISampleProvider output)
    {
        var buffer = new float[Samples / 2];
        output.Read(buffer, 0, buffer.Length).ShouldBe(buffer.Length);
        return buffer.Any(s => Math.Abs(s) > 0.01f);
    }

    [Fact]
    public void ATransmission_IsHeardOnlyThroughTheTransmissionOutput()
    {
        _replayer.Play(Transmission(), false);

        Hears(_replayer.LineCallOutput).ShouldBeFalse();
        Hears(_replayer.TransmissionOutput).ShouldBeTrue();
    }

    [Fact]
    public void PlayingALineCall_StopsTheTransmissionReplaying()
    {
        _replayer.Play(Transmission(), false);
        var lineCall = LineCall();

        _replayer.Play(lineCall, false);

        Hears(_replayer.TransmissionOutput).ShouldBeFalse();
        Hears(_replayer.LineCallOutput).ShouldBeTrue();
        _replayer.Status()!.Clip.ShouldBe(lineCall);
    }

    [Fact]
    public void StopTransmission_LeavesALineCallPlaying()
    {
        var lineCall = LineCall();
        _replayer.Play(lineCall, false);

        _replayer.StopTransmission();

        _replayer.Status()!.Clip.ShouldBe(lineCall);
        _replayer.StopLineCall();
        _replayer.Status().ShouldBeNull();
    }

    [Fact]
    public void APausedReplay_IsSilentUntilResumed()
    {
        _replayer.Play(Transmission(), false);

        _replayer.Pause();
        _replayer.Status()!.Paused.ShouldBeTrue();
        Hears(_replayer.TransmissionOutput).ShouldBeFalse();

        _replayer.Resume();
        Hears(_replayer.TransmissionOutput).ShouldBeTrue();
    }

    [Fact]
    public void ContinuousPlay_CarriesOnIntoTheNextNewerRecording_OfEitherKind()
    {
        var transmission = Transmission();
        var lineCall = LineCall();
        _replayer.Play(transmission, true);

        var buffer = new float[Samples];
        _replayer.TransmissionOutput.Read(buffer, 0, buffer.Length);

        SpinWait.SpinUntil(() => _replayer.Status() is not null, TimeSpan.FromSeconds(5)).ShouldBeTrue();
        _replayer.Status()!.Clip.ShouldBe(lineCall);
        _replayer.Status()!.Continuous.ShouldBeTrue();
    }

    [Fact]
    public void ARecordingPlayedOnce_DoesNotCarryOn()
    {
        _replayer.Play(Transmission(), false);
        LineCall();

        var buffer = new float[Samples];
        _replayer.TransmissionOutput.Read(buffer, 0, buffer.Length);

        Thread.Sleep(100);
        _replayer.Status().ShouldBeNull();
    }
}
