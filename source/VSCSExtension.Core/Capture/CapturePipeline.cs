using System.Buffers;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Session.Messages;

namespace VSCSExtension.Core.Capture;

/// <summary>
/// The capture pipeline: the taps write what they hear into one channel, and one thread runs a
/// <see cref="CaptureProcessor"/> over it, in order.
/// </summary>
/// <remarks>
/// <para>Writing copies the audio into a pooled buffer and never waits, so a tap on an audio thread runs no capture
/// logic.</para>
/// <para>Privacy: when <see cref="AfvDisconnected"/> or <see cref="NetworkDisconnected"/> is published, a wipe goes into the
/// channel, behind what the taps wrote before it. Everything captured before it is published before
/// <see cref="CaptureWiped"/>, and nothing in progress survives it.</para>
/// <para>A timer writes a tick every 100 ms, so that streams that stop still end.</para>
/// </remarks>
public sealed class CapturePipeline : ICaptureWriter, IDisposable
{
    static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(100);

    readonly TimeProvider _time;
    readonly CaptureProcessor _processor;
    readonly Channel<CaptureEvent> _events = Channel.CreateUnbounded<CaptureEvent>(new UnboundedChannelOptions
    {
        SingleReader = true,
    });
    readonly Thread _thread;
    readonly ITimer _timer;
    readonly IDisposable[] _subscriptions;

    public CapturePipeline(IMessageBus bus, TimeProvider time, ILogger<CapturePipeline> logger)
    {
        _time = time;
        _processor = new CaptureProcessor(bus, time, logger);
        _thread = new Thread(Run) { IsBackground = true, Name = "VSCS capture" };
        _thread.Start();
        _timer = time.CreateTimer(_ => Write(new Ticked(Now())), null, TickInterval, TickInterval);
        _subscriptions =
        [
            bus.Subscribe<AfvDisconnected>(_ => Write(new WipeRequested(Now(), WipeKind.Transmissions))),
            bus.Subscribe<NetworkDisconnected>(_ => Write(new WipeRequested(Now(), WipeKind.All))),
        ];
    }

    DateTime Now() => _time.GetUtcNow().UtcDateTime;

    public void Audio(SourceId source, short[] samples, int count)
    {
        var copy = ArrayPool<short>.Shared.Rent(count);
        Array.Copy(samples, copy, count);
        if (!Write(new AudioCaptured(Now(), source, copy, count)))
        {
            ArrayPool<short>.Shared.Return(copy);
        }
    }

    public void Speakers(SourceId source, uint frequencyHz, IReadOnlyList<string> callsigns, bool whileTransmitting) =>
        Write(new SpeakersChanged(Now(), source, frequencyHz, callsigns.ToList(), whileTransmitting));

    public void Gate(SourceId source, bool open) => Write(new GateChanged(Now(), source, open));

    public void Gone(SourceId source) => Write(new SourceGone(Now(), source));

    public void Context(CaptureContext context) => Write(new ContextChanged(Now(), context));

    bool Write(CaptureEvent e) => _events.Writer.TryWrite(e);

    void Run()
    {
        var reader = _events.Reader;
        while (reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
        {
            while (reader.TryRead(out var e))
            {
                _processor.Handle(e);
                if (e is AudioCaptured audio)
                {
                    ArrayPool<short>.Shared.Return(audio.Samples);
                }
            }
        }
    }

    /// <summary>Stops, once what was written before has been handled.</summary>
    public void Dispose()
    {
        foreach (var subscription in _subscriptions)
        {
            subscription.Dispose();
        }

        _timer.Dispose();
        _events.Writer.TryComplete();
        _thread.Join(TimeSpan.FromSeconds(1));
    }
}
