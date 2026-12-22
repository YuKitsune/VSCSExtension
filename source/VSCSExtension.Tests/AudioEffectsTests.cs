using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using VSCSExtension.Core.Activity.Messages;
using VSCSExtension.Core.Audio;

namespace VSCSExtension.Tests;

public sealed class AudioEffectsTests : IDisposable
{
    readonly ImmediateMessageBus _bus = new();
    readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero));
    readonly FakeMedia _media = new();
    readonly AudioEffects _effects;

    public AudioEffectsTests()
    {
        _effects = new AudioEffects(new FakeSettingsProvider<EffectsSettings>(new() { PauseMedia = true, MediaResumeSeconds = 2 }),
            _bus, _time, NullLogger<AudioEffects>.Instance);
        _effects.EnableMediaPause(_media);
    }

    public void Dispose() => _effects.Dispose();

    sealed class FakeMedia : IMediaControl
    {
        public List<string> Calls { get; } = [];

        public void PausePlaying() => Calls.Add("pause");

        public void ResumePaused() => Calls.Add("resume");

        public void Forget() => Calls.Add("forget");
    }

    [Fact]
    public void TheRadio_IsBusy_WhileThereIsAudioActivity()
    {
        _bus.Publish(new AudioActivityChanged(AudioActivity.Receiving | AudioActivity.Tone));
        var busy = _effects.RadioBusy;
        _bus.Publish(new AudioActivityChanged(AudioActivity.None));

        busy.ShouldBeTrue();
        _effects.RadioBusy.ShouldBeFalse();
    }

    [Fact]
    public void Media_PausesAtOnce_AndResumesAfterTheDelay()
    {
        _bus.Publish(new AudioActivityChanged(AudioActivity.Transmitting));
        var paused = _media.Calls.ToList();
        _bus.Publish(new AudioActivityChanged(AudioActivity.None));
        _time.Advance(TimeSpan.FromSeconds(1));
        var early = _media.Calls.ToList();
        _time.Advance(TimeSpan.FromSeconds(1.1));

        paused.ShouldBe(["pause"]);
        early.ShouldBe(["pause"]);
        _media.Calls.ShouldBe(["pause", "resume"]);
    }
}
