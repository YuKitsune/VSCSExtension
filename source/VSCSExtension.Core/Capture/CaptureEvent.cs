using VSCSExtension.Core.Capture.Messages;

namespace VSCSExtension.Core.Capture;

/// <summary>What the capture pipeline is told, in order: what the taps hear, and what capture is asked to do.</summary>
abstract record CaptureEvent(DateTime AtUtc);

sealed record AudioCaptured(DateTime AtUtc, SourceId Source, short[] Samples, int Count) : CaptureEvent(AtUtc);

sealed record SpeakersChanged(DateTime AtUtc, SourceId Source, uint FrequencyHz, IReadOnlyList<string> Callsigns, bool WhileTransmitting)
    : CaptureEvent(AtUtc);

sealed record GateChanged(DateTime AtUtc, SourceId Source, bool Open) : CaptureEvent(AtUtc);

sealed record SourceGone(DateTime AtUtc, SourceId Source) : CaptureEvent(AtUtc);

sealed record ContextChanged(DateTime AtUtc, CaptureContext Context) : CaptureEvent(AtUtc);

sealed record WipeRequested(DateTime AtUtc, WipeKind Kind) : CaptureEvent(AtUtc);

sealed record Ticked(DateTime AtUtc) : CaptureEvent(AtUtc);
