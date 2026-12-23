using Shouldly;
using VSCSExtension.Core.Capture;
using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.AudioProcessing;
using static VSCSExtension.Tests.SyntheticAudio;

namespace VSCSExtension.Tests;

/// <summary>
/// Which transmissions are kept: of the copies several receivers hear, the loudest, and no silence but the controller's
/// own.
/// </summary>
public sealed class TransmissionAssemblerTests
{
    const uint Frequency = 118_500_000;

    readonly DateTime _now = new(2026, 12, 22, 4, 0, 0, DateTimeKind.Utc);
    readonly List<RawRecording> _kept = [];
    readonly TransmissionAssembler _assembler;

    public TransmissionAssemblerTests()
    {
        _assembler = new TransmissionAssembler(_kept.Add);
    }

    // One receiver's copy of a transmission, at a speech level (real RMS)
    RawRecording Copy(double level, uint frequencyHz = Frequency, string callsign = "QFA1", bool own = false, double from = -1) => new()
    {
        Pcm = Stored(Tone(1, amplitude: level * Math.Sqrt(2))),
        StartUtc = _now.AddSeconds(from),
        EndUtc = _now.AddSeconds(from + 1),
        FrequencyHz = frequencyHz,
        Callsigns = [callsign],
        IsOwn = own,
    };

    void ReleaseAll() => _assembler.Release(_ => false, _now);

    [Theory]
    [InlineData(0.05, 0.2)]
    [InlineData(0.2, 0.05)]
    public void OfTwoCopiesOfATransmission_TheLouderIsKept(double first, double second)
    {
        _assembler.Add(Copy(first));
        _assembler.Add(Copy(second));
        ReleaseAll();

        AudioLevel.Speech(_kept.ShouldHaveSingleItem().Pcm).ShouldBe(0.2, 0.01);
        _assembler.Recent.ShouldHaveSingleItem().SpeechLevel.ShouldBe(0.2, 0.01);
    }

    [Fact]
    public void TransmissionsByDifferentStations_OrOnDifferentFrequencies_AreNotCopies()
    {
        _assembler.Add(Copy(0.1));
        _assembler.Add(Copy(0.1, callsign: "VOZ2"));
        _assembler.Add(Copy(0.1, frequencyHz: 124_400_000));
        ReleaseAll();

        _kept.Count.ShouldBe(3);
    }

    [Fact]
    public void ASilentTransmission_IsDropped_ButTheControllersOwnIsKept_AtOnce()
    {
        _assembler.Add(Copy(0.001));
        _assembler.Add(Copy(0.001, callsign: "ML-BIK_CTR", own: true));

        _kept.ShouldHaveSingleItem().IsOwn.ShouldBeTrue();
        _assembler.Waiting.ShouldBeFalse();
    }

    [Fact]
    public void ATransmission_WaitsForItsCopies_WhileAReceiverOnItsFrequencyIsReceiving()
    {
        _assembler.Add(Copy(0.1));
        _assembler.Release(hz => hz == Frequency, _now);
        var whileReceiving = _kept.Count;
        _assembler.Add(Copy(0.2));
        _assembler.Release(_ => false, _now);

        whileReceiving.ShouldBe(0);
        AudioLevel.Speech(_kept.ShouldHaveSingleItem().Pcm).ShouldBe(0.2, 0.01);
    }

    [Fact]
    public void ATransmission_WaitsNoLongerThanTheLimit()
    {
        _assembler.Add(Copy(0.1));
        _assembler.Release(_ => true, _now + TransmissionAssembler.CopyWaitLimit);

        _kept.ShouldHaveSingleItem();
    }

    [Fact]
    public void ACopyArrivingAfterTheTransmissionWasKept_IsDropped()
    {
        _assembler.Add(Copy(0.1));
        ReleaseAll();
        _assembler.Add(Copy(0.2));
        ReleaseAll();

        _kept.ShouldHaveSingleItem();
    }

    [Fact]
    public void Transmissions_AreForgotten_AfterTenMinutes()
    {
        _assembler.Add(Copy(0.1));
        ReleaseAll();
        _assembler.Prune(_now + TransmissionAssembler.RecentFor);
        var kept = _assembler.Recent.Count;
        _assembler.Prune(_now + TransmissionAssembler.RecentFor + TimeSpan.FromSeconds(1));

        kept.ShouldBe(1);
        _assembler.Recent.ShouldBeEmpty();
    }

    [Fact]
    public void Wiping_DropsWhatIsWaiting_AndForgetsWhatWasKept()
    {
        _assembler.Add(Copy(0.1));
        ReleaseAll();
        _assembler.Add(Copy(0.1, callsign: "VOZ2"));
        _assembler.Wipe();
        ReleaseAll();

        _kept.ShouldHaveSingleItem();
        _assembler.Recent.ShouldBeEmpty();
    }
}
