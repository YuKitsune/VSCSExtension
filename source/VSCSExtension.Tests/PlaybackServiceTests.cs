using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.AudioProcessing;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Playback.Messages;
using VSCSExtension.Core.Radio.Messages;

namespace VSCSExtension.Tests;

/// <summary>Playback as a module: what it does with the messages it hears.</summary>
public sealed class PlaybackServiceTests : IDisposable
{
    readonly ImmediateMessageBus _bus = new();
    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero));
    readonly FakeSettingsProvider<PlaybackSettings> _settings = new();
    readonly PlaybackService _playback;

    public PlaybackServiceTests()
    {
        _playback = new PlaybackService(_settings, _bus, _time, NullLogger<PlaybackService>.Instance);
    }

    public void Dispose() => _playback.Dispose();

    DateTime Now => _time.GetUtcNow().UtcDateTime;

    // A second of audio captured: a transmission from QFA1, a line call with SAN, or the controller's own transmission
    void Captured(bool lineCall = false, bool own = false)
    {
        Participant who = lineCall ? new CallParticipant("SAN") : new FrequencyParticipant(own ? "ML-BIK_CTR" : "QFA1", null, 118_500_000);
        _bus.Publish(new RecordingCaptured(new CapturedRecording(Now.AddSeconds(-1), Now, lineCall ? 0u : 118_500_000,
            lineCall ? "Hotline" : null, [who], Blocked: false, BlockedWhileTransmitting: false, IsOwn: own, IsSilent: false,
            OpusCodec.Encode(PcmBuffer.From(new short[48_000])), 48_000, SpeechLevel: 0.1)));
        _time.Advance(TimeSpan.FromSeconds(1));
    }

    NowPlaying? Playing => _playback.GetState().Playing;

    [Fact]
    public void ARecordingCaptured_IsKept()
    {
        Captured();
        Captured(lineCall: true);

        _playback.GetRecordings().Select(r => r.Direction).ShouldBe([RecordingDirection.Coord, RecordingDirection.Rx]);
    }

    [Fact]
    public void WipingTransmissions_KeepsTheLineCalls_AndWipingAll_KeepsNothing()
    {
        Captured();
        Captured(lineCall: true);

        _bus.Publish(new CaptureWiped(WipeKind.Transmissions));
        var afterTransmissions = _playback.GetRecordings().Select(r => r.Direction).ToList();
        _bus.Publish(new CaptureWiped(WipeKind.All));

        afterTransmissions.ShouldBe([RecordingDirection.Coord]);
        _playback.GetRecordings().ShouldBeEmpty();
    }

    [Fact]
    public void PlayLatest_PlaysTheNewestTransmissionReceived()
    {
        Captured();
        Captured(lineCall: true);
        Captured(own: true);

        _playback.PlayLatest();

        Playing.ShouldNotBeNull().Recording.Direction.ShouldBe(RecordingDirection.Rx);
    }

    [Fact]
    public void PlayLatestCoord_PlaysTheNewestLineCall()
    {
        Captured();
        Captured(lineCall: true);
        Captured(own: true);

        _playback.PlayLatestCoord();

        Playing.ShouldNotBeNull().Recording.Direction.ShouldBe(RecordingDirection.Coord);
    }

    [Fact]
    public void Pause_PausesWhatIsPlaying_AndResume_CarriesOn()
    {
        Captured();
        _playback.PlayLatest();

        _playback.Pause();
        var paused = Playing!.Paused;
        _playback.Resume();

        paused.ShouldBeTrue();
        Playing.ShouldNotBeNull().Paused.ShouldBeFalse();
    }

    [Fact]
    public void TheControllerTransmitting_StopsTheReplay()
    {
        Captured();
        _playback.PlayLatest();

        _bus.Publish(new OwnTransmissionStarted());

        Playing.ShouldBeNull();
    }

}
