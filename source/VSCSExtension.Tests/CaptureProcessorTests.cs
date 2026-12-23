using VSCSExtension.Core.AudioProcessing;
using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using VSCSExtension.Core.Capture;
using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Session.Messages;
using static VSCSExtension.Tests.SyntheticAudio;

namespace VSCSExtension.Tests;

/// <summary>Capture as a whole: what the taps write in, and what it publishes.</summary>
public sealed class CaptureProcessorTests
{
    const uint Frequency = 118_500_000;

    static readonly SourceId Rx1 = SourceId.Receiver("rx1");
    static readonly SourceId Rx2 = SourceId.Receiver("rx2");
    static readonly SourceId San = SourceId.RemoteLine("SAN");
    static readonly CallLine SanLine = new("SAN", "Hotline", IsOpen: true);

    readonly CaptureHarness _capture = new();

    DateTime Start => _capture.Time.Start.UtcDateTime;

    void Speakers(SourceId receiver, params string[] callsigns) =>
        _capture.Capture.Speakers(receiver, Frequency, callsigns, whileTransmitting: false);

    [Fact]
    public void ATransmission_IsPublished_WithWhoWasHeard_AndItsStartAndEnd()
    {
        _capture.Play((Rx1, Silence(0.5)));
        Speakers(Rx1, "QFA1");
        _capture.Play((Rx1, Tone(1)));
        Speakers(Rx1);
        _capture.Play((Rx1, Silence(0.5)));

        var recording = _capture.Recordings.ShouldHaveSingleItem();
        recording.StartUtc.ShouldBe(Start + TimeSpan.FromSeconds(0.5 - 0.15));
        recording.SampleCount.ShouldBe(Samples(1.5));
        recording.FrequencyHz.ShouldBe(Frequency);
        recording.Participants.ShouldBe([new FrequencyParticipant("QFA1", null, Frequency)]);
        recording.IsOwn.ShouldBeFalse();
        recording.SpeechLevel.ShouldBe(0.5 / Math.Sqrt(2), 0.02);
        recording.Frames.ShouldNotBeEmpty();
        _capture.Published.ShouldBe([
            new IncomingTransmissionStarted(Frequency),
            new IncomingTransmissionEnded(Frequency),
        ]);
    }

    [Fact]
    public void AnAtis_IsNotATransmission()
    {
        Speakers(Rx1, "YSSY_ATIS");
        _capture.Play((Rx1, Tone(1)));
        Speakers(Rx1);
        _capture.Play((Rx1, Silence(0.5)));

        _capture.Recordings.ShouldBeEmpty();
        _capture.Published.ShouldBeEmpty();
    }

    [Fact]
    public void AStationHeardWithAnAtis_IsATransmission_WithoutTheAtis()
    {
        Speakers(Rx1, "YSSY_ATIS", "QFA1");
        _capture.Play((Rx1, Tone(1)));
        Speakers(Rx1);
        _capture.Play((Rx1, Silence(0.5)));

        _capture.Recordings.ShouldHaveSingleItem().Participants
            .ShouldBe([new FrequencyParticipant("QFA1", null, Frequency)]);
    }

    [Fact]
    public void ATransmissionHeardByTwoReceivers_IsPublishedOnce_TheLouderCopy()
    {
        Speakers(Rx1, "QFA1");
        Speakers(Rx2, "QFA1");
        _capture.Play((Rx1, Tone(1, amplitude: 0.1)), (Rx2, Tone(1.2, amplitude: 0.4)));
        Speakers(Rx1);
        _capture.Play((Rx1, Silence(0.5)), (Rx2, Silence(0.5)));
        var whileTheOtherIsReceiving = _capture.Recordings.Count;
        Speakers(Rx2);
        _capture.Play((Rx1, Silence(0.5)), (Rx2, Silence(0.5)));

        whileTheOtherIsReceiving.ShouldBe(0);
        _capture.Recordings.ShouldHaveSingleItem().SpeechLevel.ShouldBe(0.4 / Math.Sqrt(2), 0.02);
    }

    [Fact]
    public void WhenAReceiverGoes_ItsTransmissionEnds_AndIsDropped()
    {
        Speakers(Rx1, "QFA1");
        _capture.Play((Rx1, Tone(1)));
        _capture.Capture.Gone(Rx1);
        _capture.Advance(TimeSpan.FromSeconds(5));

        _capture.Recordings.ShouldBeEmpty();
        _capture.Published.ShouldBe([
            new IncomingTransmissionStarted(Frequency),
            new IncomingTransmissionEnded(Frequency),
        ]);
    }

    [Fact]
    public void ALineCall_IsPublished_WhenItsLineHasBeenClosedFor4Seconds()
    {
        _capture.Context(SanLine);
        _capture.Play((San, Noise(1).Then(Tone(1, amplitude: 0.1), Noise(1))));
        _capture.Context();
        _capture.Advance(LineCallAssembler.Gap - TimeSpan.FromMilliseconds(500));
        var beforeTheGap = _capture.Recordings.Count;
        _capture.Advance(TimeSpan.FromSeconds(1));

        beforeTheGap.ShouldBe(0);
        var call = _capture.Recordings.ShouldHaveSingleItem();
        call.FrequencyHz.ShouldBe(0u);
        call.Line.ShouldBe("Hotline");
        call.Participants.ShouldBe([new CallParticipant("SAN")]);
        call.IsSilent.ShouldBeFalse();
    }

    [Fact]
    public void ALineOpenWithNobodyTalking_IsPublished_AsASilentCall_WithNoAudio()
    {
        _capture.Context(SanLine);
        _capture.Advance(TimeSpan.FromSeconds(2));
        _capture.Context();
        _capture.Advance(TimeSpan.FromSeconds(10));

        var call = _capture.Recordings.ShouldHaveSingleItem();
        call.IsSilent.ShouldBeTrue();
        call.Frames.ShouldBeEmpty();
        call.SampleCount.ShouldBe(0);
    }

    [Fact]
    public void ATransmissionThatAlsoCameDownTheLine_IsKeptAsATransmission_AndLeftOutOfTheCall()
    {
        // SAN keys up with the line open: heard on frequency, and on the line
        _capture.Context(SanLine);
        _capture.Play((Rx1, Silence(1)), (San, Noise(1)));
        _capture.Capture.Speakers(Rx1, Frequency, ["SAN"], whileTransmitting: false);
        _capture.Play((Rx1, Tone(1, amplitude: 0.2)), (San, Tone(1, amplitude: 0.2)));
        _capture.Capture.Speakers(Rx1, Frequency, [], whileTransmitting: false);
        _capture.Play((Rx1, Silence(2)), (San, Noise(2)));
        _capture.Context();
        _capture.Advance(TimeSpan.FromSeconds(10));

        _capture.Recordings.Count.ShouldBe(2);
        _capture.Recordings[0].FrequencyHz.ShouldBe(Frequency);
        _capture.Recordings[1].IsSilent.ShouldBeTrue();
    }

    [Fact]
    public void WipingTransmissions_DropsThoseInProgress_ButNotTheLineCall()
    {
        _capture.Context(SanLine);
        Speakers(Rx1, "QFA1");
        _capture.Play((Rx1, Tone(1)), (San, Noise(1).Then(Tone(1, amplitude: 0.1), Noise(0.5))));
        _capture.Capture.Wipe(WipeKind.Transmissions);
        Speakers(Rx1);
        _capture.Play((Rx1, Silence(0.5)));
        _capture.Context();
        _capture.Advance(TimeSpan.FromSeconds(10));

        _capture.Recordings.ShouldHaveSingleItem().FrequencyHz.ShouldBe(0u);
        _capture.Published.ShouldContain(new CaptureWiped(WipeKind.Transmissions));
        _capture.Published.OfType<IncomingTransmissionEnded>().Count().ShouldBe(1);
    }

    [Fact]
    public void WipingAll_DropsTheLineCallToo_AndItsLineAudioEnds()
    {
        _capture.Context(SanLine);
        _capture.Play((San, Noise(1).Then(Tone(1, amplitude: 0.1), Noise(1.5))));
        _capture.Capture.Wipe(WipeKind.All);
        _capture.Context();
        _capture.Advance(TimeSpan.FromSeconds(10));

        _capture.Recordings.ShouldBeEmpty();
        _capture.Published.ShouldContain(new CaptureWiped(WipeKind.All));
        _capture.Published.OfType<LineAudioEnded>().Count().ShouldBe(1);
    }
}

/// <summary><see cref="CapturePipeline"/>: the processor on its own thread, behind a channel.</summary>
public sealed class CapturePipelineTests
{
    [Fact]
    public void ADisconnect_WipesAfterWhatWasWrittenBeforeIt_IsPublished()
    {
        using var bus = new MessageBus(NullLogger<MessageBus>.Instance);
        var published = new BlockingCollection<object>();
        bus.Subscribe<RecordingCaptured>(published.Add);
        bus.Subscribe<CaptureWiped>(published.Add);
        using var pipeline = new CapturePipeline(bus, TimeProvider.System, NullLogger<CapturePipeline>.Instance);
        var rx = SourceId.Receiver("rx");
        var samples = new short[Block];

        pipeline.Speakers(rx, 118_500_000, ["QFA1"], whileTransmitting: false);
        Write(Tone(1, amplitude: 0.2));
        pipeline.Speakers(rx, 118_500_000, [], whileTransmitting: false);
        Write(Silence(0.5));
        bus.Publish(new AfvDisconnected());

        published.TryTake(out var first, TimeSpan.FromSeconds(10)).ShouldBeTrue();
        published.TryTake(out var second, TimeSpan.FromSeconds(10)).ShouldBeTrue();
        first.ShouldBeOfType<RecordingCaptured>();
        second.ShouldBe(new CaptureWiped(WipeKind.Transmissions));

        void Write(float[] audio)
        {
            for (var at = 0; at < audio.Length; at += Block)
            {
                var count = CaptureFormat.FromMix(audio, at, Math.Min(Block, audio.Length - at), samples);
                pipeline.Audio(rx, samples, count);
            }
        }
    }
}

/// <summary>Blocking: a station heard over the controller's transmission, which capture publishes.</summary>
public sealed class BlockingCaptureTests
{
    const uint Frequency = 118_500_000;
    static readonly SourceId Rx1 = SourceId.Receiver("rx1");
    static readonly SourceId Rx2 = SourceId.Receiver("rx2");

    readonly CaptureHarness _capture = new();
    readonly List<object> _blocking = [];

    public BlockingCaptureTests()
    {
        _capture.Bus.Subscribe<BlockingStarted>(_blocking.Add);
        _capture.Bus.Subscribe<BlockingEnded>(_blocking.Add);
    }

    void Speakers(SourceId receiver, bool whileTransmitting, params string[] callsigns) =>
        _capture.Capture.Speakers(receiver, Frequency, callsigns, whileTransmitting);

    [Fact]
    public void AStationHeardOverTheControllersTransmission_Blocks_UntilTheyStop()
    {
        Speakers(Rx1, whileTransmitting: true, "QFA1", "VOZ2");
        Speakers(Rx1, whileTransmitting: true, "QFA1");
        Speakers(Rx1, whileTransmitting: true);

        _blocking.ShouldBe([new BlockingStarted(Frequency, "QFA1"), new BlockingEnded(Frequency)]);
    }

    [Fact]
    public void Blocking_Ends_WhenTheControllerStopsTransmitting_ThoughTheStationIsStillHeard()
    {
        Speakers(Rx1, whileTransmitting: true, "QFA1");
        Speakers(Rx1, whileTransmitting: false, "QFA1");
        _capture.Play((Rx1, Tone(0.5)));
        Speakers(Rx1, whileTransmitting: false);
        _capture.Play((Rx1, Silence(0.5)));

        _blocking.ShouldBe([new BlockingStarted(Frequency, "QFA1"), new BlockingEnded(Frequency)]);
        _capture.Recordings.ShouldHaveSingleItem().BlockedWhileTransmitting.ShouldBeTrue();
    }

    [Fact]
    public void AnAtisHeardOverTheControllersTransmission_DoesNotBlock()
    {
        Speakers(Rx1, whileTransmitting: true, "YSSY_ATIS");
        Speakers(Rx1, whileTransmitting: true);

        _blocking.ShouldBeEmpty();
    }

    [Fact]
    public void AStationHeard_WhenTheControllerIsNotTransmitting_DoesNotBlock()
    {
        Speakers(Rx1, whileTransmitting: false, "QFA1");
        Speakers(Rx1, whileTransmitting: false);

        _blocking.ShouldBeEmpty();
    }

    [Fact]
    public void EachReceiver_Blocks_OnItsOwn()
    {
        Speakers(Rx1, whileTransmitting: true, "QFA1");
        Speakers(Rx2, whileTransmitting: true, "QFA1");
        Speakers(Rx1, whileTransmitting: true);

        _blocking.ShouldBe([
            new BlockingStarted(Frequency, "QFA1"),
            new BlockingStarted(Frequency, "QFA1"),
            new BlockingEnded(Frequency),
        ]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Blocking_Ends_WhenTheReceiverGoes_OrTransmissionsAreWiped(bool wiped)
    {
        Speakers(Rx1, whileTransmitting: true, "QFA1");

        if (wiped)
        {
            _capture.Capture.Wipe(WipeKind.Transmissions);
        }
        else
        {
            _capture.Capture.Gone(Rx1);
        }

        _blocking.ShouldBe([new BlockingStarted(Frequency, "QFA1"), new BlockingEnded(Frequency)]);
    }
}
