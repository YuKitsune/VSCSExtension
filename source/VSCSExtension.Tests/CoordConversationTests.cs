using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Playback.Audio;
using static VSCSExtension.Tests.SyntheticAudio;

namespace VSCSExtension.Tests;

/// <summary>
/// Pins how a line call's utterances become one recording today: mixed on one timeline, pauses kept, frequency audio that
/// bled into the line left out, and each side brought up to the same level.
/// </summary>
public sealed class CoordConversationTests
{
    const uint Frequency = 124_400_000;

    static readonly CoordLineInfo[] San = [new("SAN", "Hotline", IsOpen: true)];
    static readonly CoordLineInfo[] NoLines = [];

    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero));
    readonly DateTime _start;
    readonly RecordingSink _sink = new();
    readonly ClipStore _store;
    readonly CoordConversation _conversation;

    public CoordConversationTests()
    {
        _start = _time.GetUtcNow().UtcDateTime;
        _store = new ClipStore(_time);
        _conversation = new CoordConversation(_sink, _store, _time);
    }

    DateTime At(double seconds) => _start + TimeSpan.FromSeconds(seconds);

    // Playback ticks the conversation every 200 ms with the lines open then
    void Until(double seconds, CoordLineInfo[] lines)
    {
        while (_time.GetUtcNow().UtcDateTime < At(seconds))
        {
            _time.Advance(TimeSpan.FromMilliseconds(200));
            _conversation.Tick(lines, lineAudio: false);
        }
    }

    // What CoordRecorder hands on: someone's utterance, at a speech level (real RMS)
    RawRecording Said(string who, double from, double seconds, double level, bool own = false) => new()
    {
        Pcm = Stored(Tone(seconds, amplitude: level * Math.Sqrt(2))),
        StartUtc = At(from),
        EndUtc = At(from + seconds),
        Callsigns = [who],
        IsOwn = own,
    };

    // A transmission kept on a frequency, from who
    void Transmission(string callsign, double from, double seconds) => _store.Add(new Clip(_store.NextId(), At(from),
        At(from + seconds), Frequency, null, [new FrequencyParticipant(callsign, null, Frequency)], false, [],
        Samples(seconds)));

    static bool Silent(PcmBuffer pcm, double at) =>
        Enumerable.Range(Samples(at), Block).All(i => pcm[i] == 0);

    [Fact]
    public void BothSides_AreMixedOnOneTimeline_WithThePausesKept()
    {
        Until(1, San);
        _conversation.Add(Said("SAN", 0, 1, 0.1));
        Until(2.5, San);
        _conversation.Add(Said("ML-BIK_CTR", 1.5, 1, 0.1, own: true));
        Until(3, San);
        Until(10, NoLines);

        var call = _sink.Recordings.ShouldHaveSingleItem();
        call.StartUtc.ShouldBe(At(0));
        call.EndUtc.ShouldBe(At(2.5));
        call.Pcm.Length.ShouldBe(Samples(2.5));
        Silent(call.Pcm, 0.5).ShouldBeFalse();
        Silent(call.Pcm, 1.25).ShouldBeTrue();
        Silent(call.Pcm, 2).ShouldBeFalse();
        call.Participants.ShouldBe([new CallParticipant("SAN")]);
        call.Line.ShouldBe("Hotline");
        call.FrequencyHz.ShouldBe(0u);
        call.IsOwn.ShouldBeFalse();
    }

    [Fact]
    public void ACall_WhereOnlyTheControllerSpoke_IsTheirOwn()
    {
        Until(1, San);
        _conversation.Add(Said("ML-BIK_CTR", 0, 1, 0.1, own: true));
        Until(10, NoLines);

        var call = _sink.Recordings.ShouldHaveSingleItem();
        call.IsOwn.ShouldBeTrue();
        call.Participants.ShouldBe([new CallParticipant("SAN")]);
    }

    [Fact]
    public void ALongPause_WhileTheLineIsOpen_IsStillOneCall()
    {
        Until(1, San);
        _conversation.Add(Said("SAN", 0, 1, 0.1));
        Until(11, San);
        _conversation.Add(Said("SAN", 10, 1, 0.1));
        Until(20, NoLines);

        _sink.Recordings.ShouldHaveSingleItem().Pcm.Length.ShouldBe(Samples(11));
    }

    [Fact]
    public void WithoutLines_A4SecondGap_SplitsTheCall_AndTheSpeakersAreWhoItWasWith()
    {
        Until(1, NoLines);
        _conversation.Add(Said("SAN", 0, 1, 0.1));
        Until(7, NoLines);
        _conversation.Add(Said("WOL", 6, 1, 0.1));
        Until(15, NoLines);

        _sink.Recordings.Select(r => r.Participants!.Single()).ShouldBe([new CallParticipant("SAN"), new CallParticipant("WOL")]);
        _sink.Recordings.ShouldAllBe(r => r.Line == null);
    }

    [Fact]
    public void ALineOpenWithNobodyTalking_IsASilentCall()
    {
        Until(2, San);
        Until(10, NoLines);

        var call = _sink.Recordings.ShouldHaveSingleItem();
        call.IsSilent.ShouldBeTrue();
        call.StartUtc.ShouldBe(At(0.2));
        call.EndUtc.ShouldBe(At(2));
        call.Participants.ShouldBe([new CallParticipant("SAN")]);
        call.Line.ShouldBe("Hotline");
    }

    [Fact]
    public void ATransmissionThatAlsoCameDownTheLine_IsLeftOut()
    {
        // SAN keyed up with the line open: heard on frequency, and on the line
        Transmission("SAN", 0, 1);
        Until(1, San);
        _conversation.Add(Said("SAN", 0, 1, 0.1));
        Until(10, NoLines);

        _sink.Recordings.ShouldHaveSingleItem().IsSilent.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0.003, false)] // vatSys mixes a controller's frequency into their line at 1.4%
    [InlineData(0.05, true)]
    public void QuietLineAudio_DuringATransmission_IsTheTransmissionLoopingBack(double level, bool kept)
    {
        Transmission("QFA1", 0, 1);
        Until(1, NoLines);
        _conversation.Add(Said("SAN", 0, 1, level));
        Until(10, NoLines);

        _sink.Recordings.Count.ShouldBe(kept ? 1 : 0);
    }

    [Theory]
    [InlineData(0.02, 0.1)] // Brought up to 0.1
    [InlineData(0.005, 0.04)] // At most 8 times
    [InlineData(0.3, 0.3)] // Never turned down
    public void EachSide_IsBroughtUpToTheSameLevel(double level, double mixed)
    {
        Until(1, NoLines);
        _conversation.Add(Said("SAN", 0, 1, level));
        Until(10, NoLines);

        AudioLevel.Speech(_sink.Recordings.Single().Pcm).ShouldBe(mixed, mixed * 0.05);
    }
}
