using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Capture;
using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.AudioProcessing;
using static VSCSExtension.Tests.SyntheticAudio;

namespace VSCSExtension.Tests;

/// <summary>
/// How a line call's utterances become one recording: mixed on one timeline, pauses kept, frequency audio that bled into
/// the line left out, and each side brought up to the same level.
/// </summary>
public sealed class LineCallAssemblerTests
{
    const uint Frequency = 124_400_000;

    static readonly CallLine[] San = [new("SAN", "Hotline", IsOpen: true)];
    static readonly CallLine[] NoLines = [];

    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero));
    readonly DateTime _start;
    readonly List<RawRecording> _calls = [];
    readonly List<RecentTransmission> _transmissions = [];
    readonly LineCallAssembler _assembler;

    public LineCallAssemblerTests()
    {
        _start = _time.GetUtcNow().UtcDateTime;
        _assembler = new LineCallAssembler(() => _transmissions, _calls.Add);
    }

    DateTime At(double seconds) => _start + TimeSpan.FromSeconds(seconds);

    // Capture ticks the assembler with the lines open then
    void Until(double seconds, CallLine[] lines)
    {
        while (_time.GetUtcNow().UtcDateTime < At(seconds))
        {
            _time.Advance(TimeSpan.FromMilliseconds(200));
            _assembler.Tick(lines, lineAudio: false, _time.GetUtcNow().UtcDateTime);
        }
    }

    // What a VoiceSegmenter hands on: someone's utterance, at a speech level (real RMS)
    RawRecording Said(string who, double from, double seconds, double level, bool own = false) => new()
    {
        Pcm = Stored(Tone(seconds, amplitude: level * Math.Sqrt(2))),
        StartUtc = At(from),
        EndUtc = At(from + seconds),
        Callsigns = [who],
        IsOwn = own,
    };

    // A transmission captured on a frequency, from who
    void Transmission(string callsign, double from, double seconds) => _transmissions.Add(new RecentTransmission(Frequency,
        At(from), At(from + seconds), [callsign], SpeechLevel: 0, Rms: 0, IsOwn: false));

    static bool Silent(PcmBuffer pcm, double at) =>
        Enumerable.Range(Samples(at), Block).All(i => pcm[i] == 0);

    [Fact]
    public void BothSides_AreMixedOnOneTimeline_WithThePausesKept()
    {
        Until(1, San);
        _assembler.Add(Said("SAN", 0, 1, 0.1), _time.GetUtcNow().UtcDateTime);
        Until(2.5, San);
        _assembler.Add(Said("ML-BIK_CTR", 1.5, 1, 0.1, own: true), _time.GetUtcNow().UtcDateTime);
        Until(3, San);
        Until(10, NoLines);

        var call = _calls.ShouldHaveSingleItem();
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
        _assembler.Add(Said("ML-BIK_CTR", 0, 1, 0.1, own: true), _time.GetUtcNow().UtcDateTime);
        Until(10, NoLines);

        var call = _calls.ShouldHaveSingleItem();
        call.IsOwn.ShouldBeTrue();
        call.Participants.ShouldBe([new CallParticipant("SAN")]);
    }

    [Fact]
    public void ALongPause_WhileTheLineIsOpen_IsStillOneCall()
    {
        Until(1, San);
        _assembler.Add(Said("SAN", 0, 1, 0.1), _time.GetUtcNow().UtcDateTime);
        Until(11, San);
        _assembler.Add(Said("SAN", 10, 1, 0.1), _time.GetUtcNow().UtcDateTime);
        Until(20, NoLines);

        _calls.ShouldHaveSingleItem().Pcm.Length.ShouldBe(Samples(11));
    }

    [Fact]
    public void WithoutLines_A4SecondGap_SplitsTheCall_AndTheSpeakersAreWhoItWasWith()
    {
        Until(1, NoLines);
        _assembler.Add(Said("SAN", 0, 1, 0.1), _time.GetUtcNow().UtcDateTime);
        Until(7, NoLines);
        _assembler.Add(Said("WOL", 6, 1, 0.1), _time.GetUtcNow().UtcDateTime);
        Until(15, NoLines);

        _calls.Select(r => r.Participants!.Single()).ShouldBe([new CallParticipant("SAN"), new CallParticipant("WOL")]);
        _calls.ShouldAllBe(r => r.Line == null);
    }

    [Fact]
    public void ALineOpenWithNobodyTalking_IsASilentCall()
    {
        Until(2, San);
        Until(10, NoLines);

        var call = _calls.ShouldHaveSingleItem();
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
        _assembler.Add(Said("SAN", 0, 1, 0.1), _time.GetUtcNow().UtcDateTime);
        Until(10, NoLines);

        _calls.ShouldHaveSingleItem().IsSilent.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0.003, false)] // vatSys mixes a controller's frequency into their line at 1.4%
    [InlineData(0.05, true)]
    public void QuietLineAudio_DuringATransmission_IsTheTransmissionLoopingBack(double level, bool kept)
    {
        Transmission("QFA1", 0, 1);
        Until(1, NoLines);
        _assembler.Add(Said("SAN", 0, 1, level), _time.GetUtcNow().UtcDateTime);
        Until(10, NoLines);

        _calls.Count.ShouldBe(kept ? 1 : 0);
    }

    [Theory]
    [InlineData(0.02, 0.1)] // Brought up to 0.1
    [InlineData(0.005, 0.04)] // At most 8 times
    [InlineData(0.3, 0.3)] // Never turned down
    public void EachSide_IsBroughtUpToTheSameLevel(double level, double mixed)
    {
        Until(1, NoLines);
        _assembler.Add(Said("SAN", 0, 1, level), _time.GetUtcNow().UtcDateTime);
        Until(10, NoLines);

        AudioLevel.Speech(_calls.Single().Pcm).ShouldBe(mixed, mixed * 0.05);
    }
}
