using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Playback.Audio;

namespace VSCSExtension.Tests;

public sealed class ClipFinalizerTests : IDisposable
{
    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 4, 0, 0, TimeSpan.Zero));
    readonly ClipStore _store;
    readonly ClipFinalizer _finalizer;

    public ClipFinalizerTests()
    {
        _store = new ClipStore(_time);
        _finalizer = new ClipFinalizer(_store, NullLogger.Instance);
    }

    public void Dispose() => _finalizer.Dispose();

    DateTime Now => _time.GetUtcNow().UtcDateTime;

    // A 1 kHz tone, long enough to take a while to encode
    RawRecording Recording(uint frequencyHz, int seconds, string party = "SAN")
    {
        var pcm = new short[AudioFormat.SampleRate * seconds];
        for (var i = 0; i < pcm.Length; i++) pcm[i] = (short)(8000 * Math.Sin(2 * Math.PI * 1000 * i / AudioFormat.SampleRate));
        return new RawRecording
        {
            Pcm = PcmBuffer.From(pcm),
            StartUtc = Now.AddSeconds(-seconds),
            EndUtc = Now,
            FrequencyHz = frequencyHz,
            Callsigns = ["QFA1"],
            Participants = frequencyHz == 0 ? [new CallParticipant(party)] : null,
        };
    }

    // The finalizer takes recordings in order, on one thread: once this line call is stored, those before it are done
    void WaitForLineCall()
    {
        _finalizer.Add(Recording(0, 1, "LAST"));
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!_store.Snapshot().Any(c => c.Participants.OfType<CallParticipant>().Any(p => p.PositionId == "LAST")))
        {
            DateTime.UtcNow.ShouldBeLessThan(until);
            Thread.Sleep(10);
        }
    }

    [Fact]
    public void ATransmissionBeingEncoded_WhenTransmissionsAreWiped_IsNeverStored()
    {
        _finalizer.Add(Recording(118_500_000, 60));
        Thread.Sleep(50); // the finalizer is encoding it now

        _finalizer.DiscardPendingTransmissions();
        _store.ClearTransmissions();
        WaitForLineCall();

        _store.Snapshot().ShouldNotContain(c => !c.IsCoord);
    }

    [Fact]
    public void WipingTransmissions_KeepsTheLineCalls()
    {
        _finalizer.Add(Recording(118_500_000, 60));
        _finalizer.Add(Recording(0, 2));

        _finalizer.DiscardPendingTransmissions();
        WaitForLineCall();

        _store.Snapshot().Count(c => c.IsCoord).ShouldBe(2);
    }

    // ------------------------------------------------------------------ copies, and silence

    // One receiver's copy of a transmission, at a speech level (real RMS)
    RawRecording Copy(double level, uint frequencyHz = 118_500_000, string callsign = "QFA1", bool own = false) => new()
    {
        Pcm = SyntheticAudio.Stored(SyntheticAudio.Tone(1, amplitude: level * Math.Sqrt(2))),
        StartUtc = Now.AddSeconds(-1),
        EndUtc = Now,
        FrequencyHz = frequencyHz,
        Callsigns = [callsign],
        IsOwn = own,
    };

    [Theory]
    [InlineData(0.05, 0.2)]
    [InlineData(0.2, 0.05)]
    public void OfTwoCopiesOfATransmission_TheLouderIsKept(double first, double second)
    {
        _finalizer.Add(Copy(first));
        _finalizer.Add(Copy(second));
        WaitForLineCall();

        _store.Snapshot().Where(c => !c.IsCoord).ShouldHaveSingleItem().SpeechLevel.ShouldBe(0.2, 0.01);
    }

    [Fact]
    public void TransmissionsByDifferentStations_OrOnDifferentFrequencies_AreNotCopies()
    {
        _finalizer.Add(Copy(0.1));
        _finalizer.Add(Copy(0.1, callsign: "VOZ2"));
        _finalizer.Add(Copy(0.1, frequencyHz: 124_400_000));
        WaitForLineCall();

        _store.Snapshot().Count(c => !c.IsCoord).ShouldBe(3);
    }

    [Fact]
    public void ASilentTransmission_IsDropped_ButTheControllersOwnIsKept()
    {
        _finalizer.Add(Copy(0.001));
        _finalizer.Add(Copy(0.001, callsign: "ML-BIK_CTR", own: true));
        WaitForLineCall();

        _store.Snapshot().Where(c => !c.IsCoord).ShouldHaveSingleItem().IsOwn.ShouldBeTrue();
    }

    [Fact]
    public void ASilentLineCall_IsKept_WithNoAudio()
    {
        _finalizer.Add(new RawRecording
        {
            StartUtc = Now.AddSeconds(-5),
            EndUtc = Now,
            Participants = [new CallParticipant("SAN")],
            Line = "Hotline",
            IsSilent = true,
        });
        WaitForLineCall();

        var call = _store.Snapshot().Single(c => c.Participants.Contains(new CallParticipant("SAN")));
        call.IsSilent.ShouldBeTrue();
        call.Line.ShouldBe("Hotline");
        call.FrameCount.ShouldBe(0);
    }
}
