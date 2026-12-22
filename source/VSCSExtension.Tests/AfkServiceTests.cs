using VSCSExtension.Core.Afk.Messages;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Afk;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Tests;

public class AfkServiceTests : IDisposable
{
    readonly FakeRequestBreak _requestBreak = new();
    readonly MessageBus _bus = new(NullLogger<MessageBus>.Instance);
    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 4, 0, 0, TimeSpan.Zero));
    readonly List<bool> _published = [];
    readonly IDisposable _subscription;
    readonly AfkService _afk;

    public AfkServiceTests()
    {
        _subscription = _bus.Subscribe<AfkChanged>(m => _published.Add(m.On));
        _afk = new AfkService(_requestBreak, _bus, _time, NullLogger<AfkService>.Instance);
        _afk.Start();
    }

    public void Dispose()
    {
        _afk.Dispose();
        _subscription.Dispose();
    }

    [Fact]
    public void TurningItOnAndOff_PublishesIt_AndKeepsTheTimeAway()
    {
        _afk.Set(true);
        _time.Advance(TimeSpan.FromMinutes(2));
        _afk.Set(false);
        _afk.Set(false);

        _bus.Settle();
        _published.ShouldBe([true, false]);
        var away = _afk.Periods.ShouldHaveSingleItem();
        away.StartUtc.ShouldBe(new DateTime(2026, 12, 21, 4, 0, 0, DateTimeKind.Utc));
        away.EndUtc.ShouldBe(new DateTime(2026, 12, 21, 4, 2, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void TurningItOn_RequestsABreak_AndTurningItOff_EndsIt()
    {
        _afk.Set(true);
        var requested = _requestBreak.On;
        _afk.Set(false);

        requested.ShouldBeTrue();
        _requestBreak.On.ShouldBeFalse();
    }

    [Fact]
    public void TurningRequestBreakOff_EndsAfk()
    {
        _afk.Set(true);
        _time.Advance(TimeSpan.FromMilliseconds(200));

        _requestBreak.On = false;
        _time.Advance(TimeSpan.FromMilliseconds(200));

        _afk.On.ShouldBeFalse();
        _bus.Settle();
        _published.ShouldBe([true, false]);
    }

    [Fact]
    public void ABreak_IsRequestedOnceConnected()
    {
        _requestBreak.Available = false;
        _afk.Set(true);
        _time.Advance(TimeSpan.FromMilliseconds(200));
        var whileDisconnected = _requestBreak.On;

        _requestBreak.Available = true;
        _time.Advance(TimeSpan.FromMilliseconds(200));

        whileDisconnected.ShouldBeFalse();
        _requestBreak.On.ShouldBeTrue();
        _afk.On.ShouldBeTrue();
    }

    [Fact]
    public async Task ReadingAfk_NeverWaits_ForVatSysToSetRequestBreak()
    {
        using var vatSys = new ManualResetEventSlim();
        _requestBreak.Gate = vatSys;

        var turningOn = Task.Run(() => _afk.Set(true));
        _requestBreak.Setting.Wait(TimeSpan.FromSeconds(5)).ShouldBeTrue();
        var state = Task.Run(() => _afk.GetState());
        var readAtOnce = state.Wait(TimeSpan.FromSeconds(5));
        vatSys.Set();
        await turningOn;

        readAtOnce.ShouldBeTrue();
        state.Result.On.ShouldBeTrue();
        _requestBreak.On.ShouldBeTrue();
    }

    [Fact]
    public async Task TurningItOff_WhileABreakIsBeingRequested_EndsTheBreak()
    {
        using var vatSys = new ManualResetEventSlim();
        _requestBreak.Gate = vatSys;

        var turningOn = Task.Run(() => _afk.Set(true));
        _requestBreak.Setting.Wait(TimeSpan.FromSeconds(5)).ShouldBeTrue();
        var turningOff = Task.Run(() => _afk.Set(false));
        SpinWait.SpinUntil(() => !_afk.On, TimeSpan.FromSeconds(5)).ShouldBeTrue();
        vatSys.Set();
        await Task.WhenAll(turningOn, turningOff);

        _afk.On.ShouldBeFalse();
        _requestBreak.On.ShouldBeFalse();
    }

    [Fact]
    public void TimesAway_AreForgotten_ElevenMinutesAfterTheyEnd()
    {
        _afk.Set(true);
        _afk.Set(false);
        _time.Advance(TimeSpan.FromMinutes(12));

        _afk.Set(true);

        _afk.Periods.ShouldHaveSingleItem().EndUtc.ShouldBeNull();
    }
}
