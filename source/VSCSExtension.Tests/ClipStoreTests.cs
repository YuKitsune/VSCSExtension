using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Playback.Audio;

using VSCSExtension.Core.Capture.Messages;

namespace VSCSExtension.Tests;

public class ClipStoreTests
{
    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 4, 0, 0, TimeSpan.Zero));
    readonly ClipStore _store;

    public ClipStoreTests() => _store = new ClipStore(_time);

    DateTime Now => _time.GetUtcNow().UtcDateTime;

    Clip Transmission() =>
        new(_store.NextId(), Now.AddSeconds(-2), Now, 118_500_000, null, [new FrequencyParticipant("QFA1", null, 118_500_000)],
            false, [], 0);

    Clip LineCall() => new(_store.NextId(), Now.AddSeconds(-4), Now, 0, "Coldline", [new CallParticipant("SAN")], false, [], 0,
        isSilent: true);

    [Fact]
    public void TransmissionsAndLineCalls_NeverShareAnId()
    {
        var recordings = new[] { Transmission(), LineCall(), Transmission(), LineCall() };

        recordings.Select(r => r.Id).Distinct().Count().ShouldBe(recordings.Length);
    }

    [Fact]
    public void EachKind_IsKeptForItsOwnTime()
    {
        _store.TransmissionRetention = TimeSpan.FromMinutes(2);
        _store.LineCallRetention = TimeSpan.FromMinutes(4);
        var transmission = Transmission();
        var lineCall = LineCall();
        _store.Add(transmission);
        _store.Add(lineCall);

        _time.Advance(TimeSpan.FromMinutes(3));
        _store.Prune();
        _store.Snapshot().ShouldBe([lineCall]);

        _time.Advance(TimeSpan.FromMinutes(2));
        _store.Prune();
        _store.Snapshot().ShouldBeEmpty();
    }

    [Fact]
    public void KeepTimes_AreCappedPerKind()
    {
        _store.TransmissionRetention = TimeSpan.FromMinutes(30);
        _store.LineCallRetention = TimeSpan.FromMinutes(30);

        _store.TransmissionRetention.ShouldBe(ClipStore.TransmissionCap);
        _store.LineCallRetention.ShouldBe(ClipStore.LineCallCap);
    }

    [Fact]
    public void ClearTransmissions_KeepsTheLineCalls()
    {
        var lineCall = LineCall();
        _store.Add(Transmission());
        _store.Add(lineCall);

        _store.ClearTransmissions();

        _store.Snapshot().ShouldBe([lineCall]);
    }
}
