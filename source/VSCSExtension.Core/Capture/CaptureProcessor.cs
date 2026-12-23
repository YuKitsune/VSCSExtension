using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.AudioProcessing;

namespace VSCSExtension.Core.Capture;

/// <summary>
/// Everything capture does, on one thread: cuts each source's audio into utterances, assembles them into transmissions
/// and line calls, encodes them, and publishes them (<see cref="RecordingCaptured"/>), with what it sees start and end.
/// </summary>
/// <remarks>
/// <para>Each receiver has a <see cref="MarkedSegmenter"/>, the controller's frequency audio a <see cref="GatedSegmenter"/>,
/// and each voice on a line (the controller's own included) a <see cref="VoiceSegmenter"/>. Transmissions go through a
/// <see cref="TransmissionAssembler"/>, and line utterances through a <see cref="LineCallAssembler"/>.</para>
/// <para>As an <see cref="ICaptureWriter"/>, it handles what it is given at once, on the caller's thread: the tests use
/// it so. <see cref="CapturePipeline"/> runs it on the pipeline's thread. Not thread-safe.</para>
/// </remarks>
public sealed class CaptureProcessor : ICaptureWriter
{
    readonly IMessageBus _bus;
    readonly TimeProvider _time;
    readonly ILogger _logger;
    readonly Dictionary<SourceId, MarkedSegmenter> _receivers = new();
    readonly Dictionary<SourceId, VoiceSegmenter> _voices = new();
    readonly GatedSegmenter _ownFrequency;
    readonly TransmissionAssembler _transmissions;
    readonly LineCallAssembler _lineCalls;
    CaptureContext _context = CaptureContext.None;
    bool _lineAudio; // LineAudioStarted was published, and LineAudioEnded not yet
    DateTime _now; // when the event being handled happened

    public CaptureProcessor(IMessageBus bus, TimeProvider time, ILogger logger)
    {
        _bus = bus;
        _time = time;
        _logger = logger;
        _transmissions = new TransmissionAssembler(Publish);
        _lineCalls = new LineCallAssembler(() => _transmissions.Recent, Publish);
        _ownFrequency = new GatedSegmenter(_transmissions.Add);
    }

    DateTime Now() => _time.GetUtcNow().UtcDateTime;

    public void Audio(SourceId source, short[] samples, int count) => Handle(new AudioCaptured(Now(), source, samples, count));

    public void Speakers(SourceId source, uint frequencyHz, IReadOnlyList<string> callsigns, bool whileTransmitting) =>
        Handle(new SpeakersChanged(Now(), source, frequencyHz, callsigns, whileTransmitting));

    public void Gate(SourceId source, bool open) => Handle(new GateChanged(Now(), source, open));

    public void Gone(SourceId source) => Handle(new SourceGone(Now(), source));

    public void Context(CaptureContext context) => Handle(new ContextChanged(Now(), context));

    /// <summary>Drops everything of <paramref name="kind"/> in progress, and publishes <see cref="CaptureWiped"/>.</summary>
    public void Wipe(WipeKind kind) => Handle(new WipeRequested(Now(), kind));

    /// <summary>Ends what has stopped. Call regularly.</summary>
    public void Tick() => Handle(new Ticked(Now()));

    internal void Handle(CaptureEvent e)
    {
        _now = e.AtUtc;
        try
        {
            switch (e)
            {
                case AudioCaptured audio:
                    OnAudio(audio);
                    break;
                case SpeakersChanged speakers:
                    Receiver(speakers.Source).Speakers(WithoutAtises(speakers.Callsigns), speakers.FrequencyHz, speakers.WhileTransmitting, e.AtUtc);
                    break;
                case GateChanged gate when gate.Source.Kind == SourceKind.OwnFrequency:
                    _ownFrequency.Gate(gate.Open);
                    break;
                case SourceGone gone:
                    OnGone(gone.Source);
                    break;
                case ContextChanged context:
                    _context = context.Context;
                    break;
                case WipeRequested wipe:
                    OnWipe(wipe.Kind);
                    break;
                case Ticked:
                    OnTick();
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning("capture failed: {Error}", ex.GetType().Name);
        }
    }

    // An ATIS (its voice, an Audio for VATSIM bot, has the ATIS's callsign) is not a transmission: it is never recorded,
    // and never blocks. The ATIS monitor can listen to an ATIS all the time, through a receiver of its own.
    static IReadOnlyList<string> WithoutAtises(IReadOnlyList<string> callsigns) =>
        callsigns.Any(IsAtis) ? callsigns.Where(c => !IsAtis(c)).ToList() : callsigns;

    // As YSSY_ATIS: the suffix after the last underscore (or the last hyphen, if there is no underscore) is ATIS
    static bool IsAtis(string callsign)
    {
        var text = callsign.Trim();
        return text.EndsWith("_ATIS", StringComparison.OrdinalIgnoreCase)
               || (text.IndexOf('_') < 0 && text.EndsWith("-ATIS", StringComparison.OrdinalIgnoreCase));
    }

    void OnAudio(AudioCaptured audio)
    {
        switch (audio.Source.Kind)
        {
            case SourceKind.Receiver:
                Receiver(audio.Source).Audio(audio.Samples, audio.Count, audio.AtUtc);
                ReleaseTransmissions();
                break;
            case SourceKind.OwnFrequency:
                _ownFrequency.Audio(audio.Samples, audio.Count, audio.AtUtc, _context);
                break;
            case SourceKind.OwnLine or SourceKind.RemoteLine:
                Voice(audio.Source).Audio(audio.Samples, audio.Count, audio.AtUtc);
                break;
        }
    }

    void OnGone(SourceId source)
    {
        switch (source.Kind)
        {
            case SourceKind.Receiver when _receivers.TryGetValue(source, out var receiver):
                receiver.Discard();
                _receivers.Remove(source);
                ReleaseTransmissions();
                break;
            case SourceKind.OwnFrequency:
                _ownFrequency.Discard();
                break;
            case SourceKind.OwnLine or SourceKind.RemoteLine when _voices.TryGetValue(source, out var voice):
                voice.Discard();
                _voices.Remove(source);
                EndLineAudioIfNone();
                break;
        }
    }

    void OnWipe(WipeKind kind)
    {
        foreach (var receiver in _receivers.Values)
        {
            receiver.Discard();
        }

        _ownFrequency.Discard();
        _transmissions.Wipe();
        if (kind == WipeKind.All)
        {
            foreach (var voice in _voices.Values)
            {
                voice.Discard();
            }

            _voices.Clear();
            EndLineAudioIfNone();
            _lineCalls.Reset();
        }

        _bus.Publish(new CaptureWiped(kind));
    }

    void OnTick()
    {
        _ownFrequency.Tick(_now);

        // A line stream that has stopped: the line has closed
        foreach (var (source, voice) in _voices.Where(v => _now - v.Value.LastAudioUtc >= VoiceSegmenter.StreamTimeout).ToList())
        {
            voice.Finish(_now);
            _voices.Remove(source);
        }

        EndLineAudioIfNone();
        _lineCalls.Tick(_context.Lines, _voices.Count > 0, _now);
        ReleaseTransmissions();
        _transmissions.Prune(_now);
    }

    MarkedSegmenter Receiver(SourceId source)
    {
        if (!_receivers.TryGetValue(source, out var receiver))
        {
            _receivers[source] = receiver = new MarkedSegmenter(_bus, _transmissions.Add);
        }

        return receiver;
    }

    VoiceSegmenter Voice(SourceId source)
    {
        if (_voices.TryGetValue(source, out var voice))
        {
            return voice;
        }

        var own = source.Kind == SourceKind.OwnLine;
        var user = own ? string.IsNullOrEmpty(_context.Callsign) ? "You" : _context.Callsign! : source.Key;
        _voices[source] = voice = new VoiceSegmenter(user, own, _bus, utterance => _lineCalls.Add(utterance, _now));
        if (!_lineAudio)
        {
            _lineAudio = true;
            _bus.Publish(new LineAudioStarted());
        }

        return voice;
    }

    void EndLineAudioIfNone()
    {
        if (!_lineAudio || _voices.Count > 0)
        {
            return;
        }

        _lineAudio = false;
        _bus.Publish(new LineAudioEnded());
    }

    void ReleaseTransmissions()
    {
        if (_transmissions.Waiting)
        {
            _transmissions.Release(Receiving, _now);
        }
    }

    bool Receiving(uint frequencyHz) => _receivers.Values.Any(r => r.Active && r.FrequencyHz == frequencyHz);

    // Encodes a transmission or line call, and publishes it
    void Publish(RawRecording recording)
    {
        var frames = recording.IsSilent ? [] : OpusCodec.Encode(recording.Pcm);
        var captured = new CapturedRecording(
            recording.StartUtc,
            recording.EndUtc,
            recording.FrequencyHz,
            recording.Line,
            ParticipantsOf(recording),
            recording.Blocked,
            recording.BlockedWhileTransmitting,
            recording.IsOwn,
            recording.IsSilent,
            frames,
            recording.IsSilent ? 0 : recording.Pcm.Length,
            recording.IsSilent ? 0 : AudioLevel.Speech(recording.Pcm));
        recording.Pcm.Clear();
        _bus.Publish(new RecordingCaptured(captured));
    }

    // A transmission keeps its frequency even when nobody's callsign was caught
    static IReadOnlyList<Participant> ParticipantsOf(RawRecording recording) =>
        recording.Participants
        ?? (recording.Callsigns.Count == 0
            ? [new FrequencyParticipant(null, null, recording.FrequencyHz)]
            : recording.Callsigns.Select(c => (Participant)new FrequencyParticipant(c, null, recording.FrequencyHz)).ToList());
}
