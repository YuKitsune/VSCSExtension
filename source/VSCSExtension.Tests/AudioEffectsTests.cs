using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Coordination;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Playback;
using VSCSExtension.Core.Playback.Audio;

namespace VSCSExtension.Tests;

public class AudioEffectsTests : IDisposable
{
    readonly FakeRadioProvider _radio = new();
    readonly PlaybackService _playback;
    readonly AlertService _alerts;
    readonly AudioEffects _effects;

    public AudioEffectsTests()
    {
        var bus = new MessageBus(NullLogger<MessageBus>.Instance);
        var time = new FakeTimeProvider();
        var coordination = new CoordinationService([new FakeCoordinationProvider("vatsys")]);
        _playback = new PlaybackService(new FakeSettingsProvider<PlaybackSettings>(), _radio, coordination,
            new FakeSessionProvider(), bus, time, NullLogger<PlaybackService>.Instance);
        _alerts = new AlertService(new FakeSettingsProvider<AlertSettings>(), new FakeAlertOutput(), _radio, bus, time,
            NullLogger<AlertService>.Instance);
        _effects = new AudioEffects(new FakeSettingsProvider<EffectsSettings>(), _radio, coordination, _playback, _alerts,
            time, NullLogger<AudioEffects>.Instance);
    }

    public void Dispose()
    {
        _effects.Dispose();
        _alerts.Dispose();
        _playback.Dispose();
    }

    sealed class FakeReceivers : IFrequencyReceivers
    {
        public bool Receiving { get; set; }
    }

    [Fact]
    public void TheRadio_IsBusy_WhileAFrequencyCallIsReceived()
    {
        var receivers = new FakeReceivers();
        _playback.EnableFrequencyCalls(receivers);

        var quiet = _effects.RadioBusy;
        receivers.Receiving = true;
        var receiving = _effects.RadioBusy;
        _playback.DisableFrequencyCalls();

        quiet.ShouldBeFalse();
        receiving.ShouldBeTrue();
        _effects.RadioBusy.ShouldBeFalse();
    }

    [Fact]
    public void TheRadio_IsBusy_WhileTransmitting()
    {
        _radio.Transmitting = true;

        _effects.RadioBusy.ShouldBeTrue();
    }
}
