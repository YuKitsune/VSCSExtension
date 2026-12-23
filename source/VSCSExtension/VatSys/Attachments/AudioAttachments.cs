using VSCSExtension.Core.AudioProcessing;
using Microsoft.Extensions.Logging;
using VatSysExtensions.Core;
using NAudio.Wave.SampleProviders;
using VSCSExtension.Core.Audio;
using VSCSExtension.Core.Capture;
using VSCSExtension.Core.Capture.Messages;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Playback;

namespace VSCSExtension.VatSys.Attachments;

/// <summary>
/// Everything attached to vatSys's audio, each kept on vatSys's current object by an <see cref="Attachment{T}"/>:
/// <list type="bullet">
/// <item>AFV's soundcard: the receiver taps, and the transmission replay (<see cref="ReceiverTaps"/>);</item>
/// <item>AFV's mic mix: the microphone tap, for the controller's own transmissions, and the mains noise;</item>
/// <item>Mumble's protocol: the line tap, for what other controllers say on a line;</item>
/// <item>Mumble's mixer: the line call replay;</item>
/// <item>Mumble's mic mix: the line microphone tap, for the controller's side of a line call.</item>
/// </list>
/// </summary>
/// <remarks>
/// vatSys has no API for any of this, so it reaches into vatSys's internals (<see cref="VatSysBridge"/>). Each part is
/// optional: if vatSys has changed so that one part cannot work, that part is left out with an error, and the rest
/// carries on. If none can work, <see cref="CaptureUnavailable"/> is published. <see cref="Dispose"/> detaches
/// everything, so that a reloaded build of the extension can start again cleanly.
/// </remarks>
sealed class AudioAttachments(
    PlaybackService playback,
    ICaptureWriter capture,
    IEffectsState effects,
    IMessageBus bus,
    ILoggerFactory loggerFactory,
    IErrorWindow errorWindow) : IDisposable
{
    // How often the attachments check that vatSys hasn't replaced what they are attached to
    static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(250);

    readonly ILogger _logger = loggerFactory.CreateLogger<AudioAttachments>();
    readonly object _sync = new();
    readonly List<IAttachment> _attachments = [];
    OwnVoiceInput? _ownVoice;
    Timer? _timer;
    bool _disposed;

    /// <summary>Attaches what can be. Returns false if nothing can be. Call on vatSys's UI thread.</summary>
    public bool Start()
    {
        try
        {
            var missing = VatSysBridge.Validate();
            if (missing is not null)
            {
                bus.Publish(new CaptureUnavailable($"vatSys {VatSysBridge.VatSysVersion} is not supported"));
                errorWindow.ShowError(_logger,
                    $"Nothing is recorded: vatSys {VatSysBridge.VatSysVersion} has changed inside ({missing}). Check for an update to the VSCS Extension.");
                return false;
            }

            AddFrequency();
            var lines = AddLines();
            AddMicrophone(lines);
            _timer = new Timer(_ => Tick(), null, TimeSpan.Zero, TickInterval);
            return true;
        }
        catch (Exception ex)
        {
            bus.Publish(new CaptureUnavailable("failed to start"));
            errorWindow.ShowError(_logger, "Recording failed to start and is off.", ex);
            return false;
        }
    }

    void AddFrequency()
    {
        var logger = loggerFactory.CreateLogger<ReceiverTaps>();
        Add(new Attachment<GeoVR.Client.SoundcardSampleProvider>("AFV soundcard", VatSysBridge.GetSoundcardSampleProvider,
            soundcard => new ReceiverTaps(soundcard, capture, playback.TransmissionOutput, logger), logger));
    }

    // Returns whether line calls can be captured with this vatSys
    bool AddLines()
    {
        var missing = VatSysBridge.ValidateCoord();
        if (missing is not null)
        {
            errorWindow.ShowError(_logger,
                $"Line calls cannot be replayed with vatSys {VatSysBridge.VatSysVersion} ({missing}). Transmissions can still be replayed.");
            return false;
        }

        // What other controllers say on a line: only the lines the controller has open, as vatSys mutes the rest
        var samples = new short[4800];
        var tapSync = new object();
        Add(new Attachment<object>("line audio", () => Mumble() is { } m ? VatSysBridge.GetMumbleProtocol(m) : null,
            protocol =>
            {
                var subscription = VatSysBridge.SubscribeCoordAudio(protocol, (user, audio) =>
                {
                    if (user is null || audio is null || string.IsNullOrEmpty(user.Name))
                    {
                        return;
                    }

                    lock (tapSync)
                    {
                        if (samples.Length < audio.Length / 2)
                        {
                            samples = new short[audio.Length / 2];
                        }

                        var count = CaptureFormat.FromPcm16(audio, 0, audio.Length, samples);
                        capture.Audio(SourceId.RemoteLine(user.Name), samples, count);
                    }
                }, _logger);
                return new Detacher(() => VatSysBridge.UnsubscribeCoordAudio(protocol, subscription));
            }, _logger));

        // The line call replay, into the lines' mix: it comes out wherever line audio does, at vatSys's coord volume
        var player = playback.LineCallOutput;
        Add(new Attachment<MixingSampleProvider>("line replay", () => Mumble() is { } m ? VatSysBridge.GetMumbleMixer(m) : null,
            mixer =>
            {
                mixer.AddMixerInput(player);
                return new Detacher(() => mixer.RemoveMixerInput(player));
            }, _logger));
        return true;
    }

    void AddMicrophone(bool lines)
    {
        var missing = VatSysBridge.ValidateMic();
        if (missing is not null)
        {
            errorWindow.ShowError(_logger,
                $"Your own voice cannot be recorded with vatSys {VatSysBridge.VatSysVersion} ({missing}). Transmissions you receive still are.");
            return;
        }

        // The controller's own transmissions, gated by push to talk
        var ownVoice = _ownVoice = new OwnVoiceInput(capture, new VatSysMicrophone());
        Add(new Attachment<object>("microphone", VatSysBridge.GetAfvInputMix,
            mix =>
            {
                var subscription = VatSysBridge.SubscribeInput(mix, ownVoice.Feed, _logger);
                return new Detacher(() =>
                {
                    VatSysBridge.UnsubscribeInput(mix, subscription);
                    capture.Gone(SourceId.OwnFrequency);
                });
            }, _logger));

        AddMainsNoise();
        if (lines)
        {
            AddLineMicrophone();
        }
    }

    // The mains background noise, while it is turned on: in the AFV mic mix, so it goes out with the controller's
    // transmissions (never on lines)
    void AddMainsNoise()
    {
        var missing = VatSysBridge.ValidateMicMixer();
        if (missing is not null)
        {
            _logger.LogWarning("mains noise unavailable: {Missing}", missing);
            return;
        }

        Add(new Attachment<object>("mains noise", () => effects.Settings.MainsNoise ? VatSysBridge.GetAfvInputMix() : null,
            mix =>
            {
                var format = VatSysBridge.GetInputMixFormat(mix);
                var noise = new MainsNoise(format.SampleRate, format.Channels);
                VatSysBridge.AddInputMixSource(mix, noise);
                return new Detacher(() => VatSysBridge.RemoveInputMixSource(mix, noise));
            }, _logger));
    }

    // The controller's side of a line call: what vatSys sends to an open line (it captures the mic all the time)
    void AddLineMicrophone()
    {
        var samples = new short[4800];
        var tapSync = new object();
        Add(new Attachment<LineMicrophone>("line microphone",
            () => Mumble() is { } m && VatSysBridge.GetMumbleInputMix(m) is { } mix ? new LineMicrophone(m, mix) : null,
            microphone =>
            {
                var subscription = VatSysBridge.SubscribeInput(microphone.Mix, (buffer, offset, length) =>
                {
                    if (!VatSysBridge.IsCoordSending(microphone.Mumble))
                    {
                        return;
                    }

                    lock (tapSync)
                    {
                        if (samples.Length < length / 2)
                        {
                            samples = new short[length / 2];
                        }

                        capture.Audio(SourceId.OwnLine, samples, CaptureFormat.FromPcm16(buffer, offset, length, samples));
                    }
                }, _logger);
                return new Detacher(() => VatSysBridge.UnsubscribeInput(microphone.Mix, subscription));
            }, _logger));
    }

    // vatSys's Mumble client, and its mic mix: compared by both
    sealed record LineMicrophone(object Mumble, object Mix);

    static object? Mumble() => VatSysBridge.GetMumble();

    void Add(IAttachment attachment)
    {
        lock (_sync)
        {
            _attachments.Add(attachment);
        }
    }

    void Tick()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            foreach (var attachment in _attachments)
            {
                attachment.Tick();
            }

            _ownVoice?.Tick();
        }
    }

    /// <summary>Detaches everything.</summary>
    public void Dispose()
    {
        _timer?.Dispose();
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var attachment in _attachments)
            {
                attachment.Dispose();
            }

            _attachments.Clear();
        }
    }
}
