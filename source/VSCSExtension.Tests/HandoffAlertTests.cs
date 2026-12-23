using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Alerts.Messages;

namespace VSCSExtension.Tests;

/// <summary>Handoff Alert: the tones Alerts plays for what vatSys shows of handoffs.</summary>
public sealed class HandoffAlertTests : IDisposable
{
    readonly ImmediateMessageBus _bus = new();
    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero));
    readonly FakeAlertOutput _output = new();
    readonly FakeSettingsProvider<AlertSettings> _settings = new(new() { HandoffAlert = true, HandoffRepeatSeconds = 5 });
    readonly AlertService _alerts;

    public HandoffAlertTests()
    {
        _alerts = new AlertService(_settings, _output, _bus, _time, NullLogger<AlertService>.Instance);
    }

    public void Dispose() => _alerts.Dispose();

    static HandoffTrack Plan(string callsign, bool handoffIn = false, bool handoffOut = false, bool trackedByMe = false) =>
        new(callsign, handoffIn, handoffOut, trackedByMe);

    void Seen(params HandoffTrack[] tracks) => _bus.Publish(new HandoffsSeen(tracks));

    // The tones play in order on another thread
    async Task<List<AlertTone>> Played()
    {
        await Task.Delay(100);
        lock (_output.Played)
        {
            return _output.Played.ToList();
        }
    }

    [Fact]
    public async Task AHandoffToTheController_PlaysIncoming_AndRepeatsWhileItWaits()
    {
        Seen(Plan("QFA1"));
        Seen(Plan("QFA1", handoffIn: true));
        _time.Advance(TimeSpan.FromSeconds(4));
        Seen(Plan("QFA1", handoffIn: true));
        _time.Advance(TimeSpan.FromSeconds(1));
        Seen(Plan("QFA1", handoffIn: true));
        _time.Advance(TimeSpan.FromSeconds(5));
        Seen(Plan("QFA1", trackedByMe: true));

        (await Played()).ShouldBe([AlertTone.Incoming, AlertTone.Incoming]);
    }

    [Fact]
    public async Task AHandoffFromTheController_PlaysAccepted_WhenItIsTaken()
    {
        Seen(Plan("QFA1", trackedByMe: true));
        Seen(Plan("QFA1", handoffOut: true, trackedByMe: true));
        Seen(Plan("QFA1"));

        (await Played()).ShouldBe([AlertTone.Accepted]);
    }

    [Fact]
    public async Task ARefusal_PlaysRefused()
    {
        _bus.Publish(new HandoffRefused());

        (await Played()).ShouldBe([AlertTone.Refused]);
    }

    [Fact]
    public async Task SwitchedOff_NothingPlays()
    {
        _alerts.UpdateSettings(new AlertSettings { HandoffAlert = false });

        Seen(Plan("QFA1", handoffIn: true));
        _bus.Publish(new HandoffRefused());

        (await Played()).ShouldBeEmpty();
    }
}
