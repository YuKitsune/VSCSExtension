using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Activity;
using VSCSExtension.Core.Activity.Messages;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Alerts.Messages;
using VSCSExtension.Core.Capture;
using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Coordination.Messages;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.AudioProcessing;
using VSCSExtension.Core.Playback.Audio;
using VSCSExtension.Core.Playback.Messages;
using VSCSExtension.Core.Radio.Messages;

namespace VSCSExtension.Tests;

/// <summary><see cref="AudioActivityTracker"/>, and the modules that tell it what starts and ends.</summary>
public sealed class AudioActivityTests : IDisposable
{
    readonly ImmediateMessageBus _bus = new();
    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero));
    readonly AudioActivityTracker _tracker;
    readonly List<AudioActivity> _published = [];

    public AudioActivityTests()
    {
        _tracker = new AudioActivityTracker(_bus);
        _bus.Subscribe<AudioActivityChanged>(m => _published.Add(m.Activity));
    }

    public void Dispose() => _tracker.Dispose();

    // ------------------------------------------------------------------ the tracker

    public static TheoryData<object, object, AudioActivity> Pairs => new()
    {
        { new OwnTransmissionStarted(), new OwnTransmissionEnded(), AudioActivity.Transmitting },
        { new LineCallStarted(), new LineCallEnded(), AudioActivity.LineCall },
        { new LineAudioStarted(), new LineAudioEnded(), AudioActivity.LineAudio },
        { new ReplayStarted(), new ReplayEnded(), AudioActivity.Replay },
        { new AlertToneStarted(), new AlertToneEnded(), AudioActivity.Tone },
        { new IncomingTransmissionStarted(118_500_000), new IncomingTransmissionEnded(118_500_000), AudioActivity.Receiving },
    };

    [Theory]
    [MemberData(nameof(Pairs))]
    public void EachStart_TurnsItsActivityOn_AndItsEnd_TurnsItOff(object started, object ended, AudioActivity activity)
    {
        Publish(started);
        var during = _tracker.Activity;
        Publish(ended);

        during.ShouldBe(activity);
        _tracker.Activity.ShouldBe(AudioActivity.None);
        _published.ShouldBe([activity, AudioActivity.None]);
    }

    [Fact]
    public void Receiving_LastsUntilTheLastFrequencyEnds()
    {
        _bus.Publish(new IncomingTransmissionStarted(118_500_000));
        _bus.Publish(new IncomingTransmissionStarted(124_400_000));
        _bus.Publish(new IncomingTransmissionEnded(118_500_000));
        var oneLeft = _tracker.Activity;
        _bus.Publish(new IncomingTransmissionEnded(124_400_000));

        oneLeft.ShouldBe(AudioActivity.Receiving);
        _tracker.Activity.ShouldBe(AudioActivity.None);
    }

    [Fact]
    public void ActivitiesAddUp_AndNothingIsPublished_WhenNothingChanges()
    {
        _bus.Publish(new OwnTransmissionStarted());
        _bus.Publish(new OwnTransmissionStarted());
        _bus.Publish(new ReplayStarted());
        _bus.Publish(new OwnTransmissionEnded());

        _published.ShouldBe([
            AudioActivity.Transmitting,
            AudioActivity.Transmitting | AudioActivity.Replay,
            AudioActivity.Replay,
        ]);
    }

    void Publish(object message)
    {
        // The bus is typed: publish as the message's own type
        typeof(ImmediateMessageBus).GetMethod(nameof(ImmediateMessageBus.Publish))!
            .MakeGenericMethod(message.GetType())
            .Invoke(_bus, [message]);
    }

    // ------------------------------------------------------------------ the publishers

    [Fact]
    public void AReceivedTransmission_EndsAfterItsHangover()
    {
        var segmenter = new MarkedSegmenter(_bus, _ => { });
        var now = _time.GetUtcNow().UtcDateTime;
        var block = new short[480];

        segmenter.Speakers(["QFA1"], 118_500_000, whileTransmitting: false, now);
        segmenter.Audio(block, block.Length, now);
        segmenter.Speakers([], 118_500_000, whileTransmitting: false, now);
        var duringHangover = _tracker.Activity;
        for (var i = 0; i * block.Length <= MarkedSegmenter.HangoverSamples; i++)
        {
            segmenter.Audio(block, block.Length, now);
        }

        duringHangover.ShouldBe(AudioActivity.Receiving);
        _tracker.Activity.ShouldBe(AudioActivity.None);
    }

    [Fact]
    public void AReceivedTransmission_Ends_WhenItsReceiverGoes()
    {
        var segmenter = new MarkedSegmenter(_bus, _ => { });
        var now = _time.GetUtcNow().UtcDateTime;
        segmenter.Speakers(["QFA1"], 118_500_000, whileTransmitting: false, now);

        segmenter.Discard();

        _tracker.Activity.ShouldBe(AudioActivity.None);
    }

    [Fact]
    public void LineAudio_EndsOnceNoneHasArrivedForAMoment()
    {
        var capture = new CaptureProcessor(_bus, _time, NullLogger.Instance);

        capture.Audio(SourceId.OwnLine, new short[480], 480);
        capture.Tick();
        var arriving = _tracker.Activity;
        _time.Advance(VoiceSegmenter.StreamTimeout);
        capture.Tick();

        arriving.ShouldBe(AudioActivity.LineAudio);
        _tracker.Activity.ShouldBe(AudioActivity.None);
    }

    [Fact]
    public void ALineCall_IsOn_WhileAHotlineOrColdlineIsConnected()
    {
        var provider = new FakeCoordinationProvider("vatsys") { Bus = _bus };
        using var coordination = new CoordinationService([provider], _bus, new FakeSettingsProvider<CoordinationSettings>());
        provider.AddLine("monitor", LineState.Connected, LineType.MonitorIn);
        provider.AddLine("ringing", LineState.Outgoing, LineType.Coldline);
        provider.RaiseLinesChanged();
        var notACall = _tracker.Activity;

        provider.AddLine("hotline", LineState.Connected, LineType.Hotline);
        provider.RaiseLinesChanged();
        var hotline = _tracker.Activity;
        provider.Lines.Clear();
        provider.RaiseLinesChanged();

        notACall.ShouldBe(AudioActivity.None);
        hotline.ShouldBe(AudioActivity.LineCall);
        _tracker.Activity.ShouldBe(AudioActivity.None);
    }

    [Fact]
    public void ATone_IsOn_UntilTheLastOneQueuedEnds()
    {
        using var tones = new AlertPlayer(new FakeAlertOutput(), _bus, _time, NullLogger.Instance);

        tones.Play(AlertTone.Incoming);
        tones.Play(AlertTone.Accepted);
        _time.Advance(AlertPlayer.Length);
        var oneLeft = _tracker.Activity;
        _time.Advance(AlertPlayer.Length);

        oneLeft.ShouldBe(AudioActivity.Tone);
        _tracker.Activity.ShouldBe(AudioActivity.None);
    }

    [Fact]
    public void AReplay_IsOn_WhilePlaying_AndNotWhilePaused()
    {
        using var playback = new PlaybackService(new FakeSettingsProvider<PlaybackSettings>(), _bus, _time,
            NullLogger<PlaybackService>.Instance);
        var now = _time.GetUtcNow().UtcDateTime;
        _bus.Publish(new RecordingCaptured(new CapturedRecording(now.AddSeconds(-1), now, 118_500_000, null,
            [new FrequencyParticipant("QFA1", null, 118_500_000)], Blocked: false, BlockedWhileTransmitting: false,
            IsOwn: false, IsSilent: false, OpusCodec.Encode(PcmBuffer.From(new short[4800])), 4800, 0)));
        var clip = playback.GetRecordings().Single();

        playback.Play(clip.Id, continuously: false);
        var playing = _tracker.Activity;
        playback.Pause();
        var paused = _tracker.Activity;
        playback.Resume();
        var resumed = _tracker.Activity;
        playback.Stop();

        playing.ShouldBe(AudioActivity.Replay);
        paused.ShouldBe(AudioActivity.None);
        resumed.ShouldBe(AudioActivity.Replay);
        _tracker.Activity.ShouldBe(AudioActivity.None);
    }
}
