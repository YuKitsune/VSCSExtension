using System.Collections.Concurrent;
using Shouldly;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Audio.Messages;
using Xunit;

namespace VSCSExtension.Tests;

public sealed class InputLevelMeterTests
{
    [Fact]
    public async Task LevelsSlowerThanTheInterval_SendNoZeros_UntilTheyStop()
    {
        var audio = new FakeAudioSettings();
        var sent = new ConcurrentQueue<double>();
        var bus = new ImmediateMessageBus();
        using var levels = bus.Subscribe<InputLevelMeasured>(m => sent.Enqueue(m.Level));
        using var meter = new InputLevelMeter(audio, bus, TimeSpan.FromMilliseconds(20));
        meter.Start("ui");

        // A level every 60 ms: two intervals in three have none
        for (var i = 0; i < 6; i++)
        {
            audio.RaiseLevel(0.5);
            await Task.Delay(60);
        }

        sent.ShouldNotBeEmpty();
        sent.ShouldAllBe(level => level == 0.5);

        // Then none: after half a second, one 0 empties the meters
        await Task.Delay(800);
        sent.Count(level => level == 0).ShouldBe(1);
        sent.Last().ShouldBe(0);
    }
}
