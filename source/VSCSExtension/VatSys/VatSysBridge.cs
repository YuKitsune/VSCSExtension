using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Forms;
using System;
using GeoVR.Client;
using Microsoft.Extensions.Logging;
using NAudio.Wave.SampleProviders;
using NAudio.Wave;
using VSCSExtension.Core.Alerts;
using VSCSExtension.Core.Alerts.Messages;
using VSCSExtension.Core.Playback.Audio;
using VSCSExtension.Core.Radio;

namespace VSCSExtension.VatSys;

/// <summary>
/// Every use of vatSys / AFV internals lives here, so a vatSys update only breaks one file.
/// <see cref="Validate"/> checks all of it up front so the hooks can switch themselves off cleanly.
/// </summary>
static class VatSysBridge
{
    const BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const BindingFlags Stat = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    static readonly Assembly VatSysAssembly = typeof(vatsys.AFV).Assembly;

    // AFV audio path: AFV.instance -> Client -> Soundcards[MainSoundcardIndex] -> soundcardSampleProvider -> mixer / receiverInputs
    static readonly FieldInfo AfvInstance = typeof(vatsys.AFV).GetField("instance", Stat)!;
    static readonly FieldInfo AfvClient = typeof(vatsys.AFV).GetField("Client", Inst)!;
    static readonly FieldInfo AfvMainIndex = typeof(vatsys.AFV).GetField("MainSoundcardIndex", Inst)!;
    static readonly FieldInfo SoundcardProvider = typeof(Soundcard).GetField("soundcardSampleProvider", Inst)!;
    internal static readonly FieldInfo SspMixer = typeof(SoundcardSampleProvider).GetField("mixer", Inst)!;
    internal static readonly FieldInfo SspReceivers = typeof(SoundcardSampleProvider).GetField("receiverInputs", Inst)!;
    internal static readonly FieldInfo MixerSources = typeof(MixingSampleProvider).GetField("sources", Inst)!;

    // Input mapping, reused so the Replay key captures exactly like PTT.
    static readonly Type DirectInputCaptureType = VatSysAssembly.GetType("vatsys.DirectInputCapture")!;
    static readonly MethodInfo DicStart = DirectInputCaptureType?.GetMethod("Start", Stat)!;
    static readonly MethodInfo DicStop = DirectInputCaptureType?.GetMethod("Stop", Stat)!;
    static readonly MethodInfo DicMapInput = DirectInputCaptureType?.GetMethod("MapInput", Stat)!;
    static readonly Type InputMapType = VatSysAssembly.GetType("vatsys.InputMap")!;
    static readonly MethodInfo InputMapSerialize = InputMapType?.GetMethod("Serialize", Inst, null, Type.EmptyTypes, null)!;
    static readonly FieldInfo MmiMainForm = typeof(vatsys.MMI).GetField("MainForm", Stat)!;

    // Coordination (hotline/coldline) audio: vatSys's own Mumble client. Optional: if any of this
    // changes, only coord replay is switched off (see ValidateCoord).
    static readonly Type MumbleType = VatSysAssembly.GetType("vatsys.Mumble")!;
    static readonly FieldInfo MumbleInstance = MumbleType?.GetField("instance", Stat)!;
    static readonly FieldInfo MumbleProtocolField = MumbleType?.GetField("protocol", Inst)!;
    static readonly FieldInfo MumbleOutputField = MumbleType?.GetField("outputProvider", Inst)!;
    static readonly Type MumbleProtocolType = VatSysAssembly.GetType("vatsys.MumbleProtocol")!;
    static readonly EventInfo MumbleAudioReceived = MumbleProtocolType?.GetEvent("AudioReceived", Inst)!;
    static readonly Type MumbleAudioArgsType = VatSysAssembly.GetType("vatsys.MumbleAudioReceivedEventArgs")!;
    static readonly FieldInfo MumbleArgsUser = MumbleAudioArgsType?.GetField("User", Inst)!;
    static readonly FieldInfo MumbleArgsAudio = MumbleAudioArgsType?.GetField("Audio", Inst)!;
    static readonly Type MumbleOutputType = VatSysAssembly.GetType("vatsys.MumbleOutputProvider")!;
    static readonly FieldInfo MumbleOutputMixer = MumbleOutputType?.GetField("mixer", Inst)!;

    // Your own mic: vatSys's AFV input (sent while PTT is held) and its coord input (sent on
    // open lines). Optional: if any of this changes, only recording your own voice switches off.
    static readonly FieldInfo AfvInputMix = typeof(vatsys.AFV).GetField("inputMix", Inst)!;
    static readonly FieldInfo MumbleAudioIn = MumbleType?.GetField("audioIn", Inst)!;
    static readonly FieldInfo MumbleTargets = MumbleType?.GetField("targetSessionIds", Inst)!;
    static readonly PropertyInfo MumbleIsConnected = MumbleType?.GetProperty("IsConnected", Stat)!;
    static readonly PropertyInfo MumbleSelfMute = MumbleType?.GetProperty("SelfMute", Stat)!;
    static readonly Type InputMixType = VatSysAssembly.GetType("vatsys.InputMix")!;
    static readonly EventInfo InputMixAudio = InputMixType?.GetEvent("AudioAvailable", Inst)!;
    static readonly Type InputArgsType = VatSysAssembly.GetType("vatsys.InputAudioAvailableEventArgs")!;
    static readonly PropertyInfo InputArgsBuffer = InputArgsType?.GetProperty("Buffer", Inst)!;
    static readonly PropertyInfo InputArgsOffset = InputArgsType?.GetProperty("Offset", Inst)!;
    static readonly PropertyInfo InputArgsLength = InputArgsType?.GetProperty("Length", Inst)!;

    /// <summary>Returns null when your own mic can be recorded with this vatSys, otherwise what is missing.</summary>
    public static string? ValidateMic()
    {
        var missing = new List<string>();
        void Check(object member, string name) { if (member == null) { missing.Add(name); } }
        Check(AfvInputMix, "AFV.inputMix");
        Check(MumbleAudioIn, "Mumble.audioIn");
        Check(MumbleTargets, "Mumble.targetSessionIds");
        Check(MumbleIsConnected, "Mumble.IsConnected");
        Check(MumbleSelfMute, "Mumble.SelfMute");
        Check(InputMixAudio, "InputMix.AudioAvailable");
        Check(InputArgsBuffer, "InputAudioAvailableEventArgs.Buffer");
        Check(InputArgsOffset, "InputAudioAvailableEventArgs.Offset");
        Check(InputArgsLength, "InputAudioAvailableEventArgs.Length");
        if (AfvInputMix != null && AfvInputMix.FieldType != InputMixType)
        {
            missing.Add("AFV.inputMix type");
        }

        if (MumbleAudioIn != null && MumbleAudioIn.FieldType != InputMixType)
        {
            missing.Add("Mumble.audioIn type");
        }

        if (MumbleTargets != null && !typeof(System.Collections.ICollection).IsAssignableFrom(MumbleTargets.FieldType))
        {
            missing.Add("targetSessionIds type");
        }

        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    // Adding a source to vatSys's mic mixer (for the mains background noise). Optional: if missing, only the noise is off.
    static readonly MethodInfo InputMixAdd = InputMixType?.GetMethod("AddMixerInput", Inst, null, new[] { typeof(NAudio.Wave.ISampleProvider) }, null)!;
    static readonly MethodInfo InputMixRemove = InputMixType?.GetMethod("RemoveMixerInput", Inst, null, new[] { typeof(NAudio.Wave.ISampleProvider) }, null)!;
    static readonly PropertyInfo InputMixFormat = InputMixType?.GetProperty("WaveFormat", Inst)!;

    /// <summary>Returns null when a source can be mixed into your mic with this vatSys, otherwise what is missing.</summary>
    public static string? ValidateMicMixer()
    {
        var missing = new List<string>();
        if (InputMixAdd == null)
        {
            missing.Add("InputMix.AddMixerInput");
        }

        if (InputMixRemove == null)
        {
            missing.Add("InputMix.RemoveMixerInput");
        }

        if (InputMixFormat == null || InputMixFormat.PropertyType != typeof(NAudio.Wave.WaveFormat))
        {
            missing.Add("InputMix.WaveFormat");
        }

        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    /// <summary>The mic mix's sample rate and channel count (its mixer runs in float at this rate).</summary>
    public static NAudio.Wave.WaveFormat GetInputMixFormat(object inputMix) => (NAudio.Wave.WaveFormat)InputMixFormat.GetValue(inputMix);

    /// <summary>Mixes a source into everything vatSys sends from this mic. Its format must be float at the mix's rate.</summary>
    public static void AddInputMixSource(object inputMix, NAudio.Wave.ISampleProvider source) => InputMixAdd.Invoke(inputMix, new object[] { source });

    public static void RemoveInputMixSource(object inputMix, NAudio.Wave.ISampleProvider source) => InputMixRemove.Invoke(inputMix, new object[] { source });

    /// <summary>vatSys's AFV mic mix (16-bit mono 48 kHz), or null before AFV starts.</summary>
    public static object? GetAfvInputMix()
    {
        var afv = AfvInstance.GetValue(null);
        return afv == null ? null : AfvInputMix.GetValue(afv);
    }

    /// <summary>vatSys's coord mic mix (what it sends on open lines), or null.</summary>
    public static object? GetMumbleInputMix(object? mumble) => mumble == null ? null : MumbleAudioIn.GetValue(mumble);

    /// <summary>True while vatSys is sending your mic to at least one open line.</summary>
    public static bool IsCoordSending(object? mumble)
    {
        if (mumble == null)
        {
            return false;
        }

        if (!(bool)MumbleIsConnected.GetValue(null) || (bool)MumbleSelfMute.GetValue(null))
        {
            return false;
        }

        return MumbleTargets.GetValue(mumble) is System.Collections.ICollection c && c.Count > 0;
    }

    /// <summary>Subscribes to an InputMix's audio (16-bit mono 48 kHz). Returns the delegate to unsubscribe with.</summary>
    public static Delegate SubscribeInput(object inputMix, Action<byte[], int, int> handler, ILogger logger)
    {
        var relay = new InputRelay(handler, logger);
        var d = Delegate.CreateDelegate(InputMixAudio.EventHandlerType, relay, typeof(InputRelay).GetMethod(nameof(InputRelay.OnAudio)));
        InputMixAudio.AddEventHandler(inputMix, d);
        return d;
    }

    public static void UnsubscribeInput(object inputMix, Delegate d) => InputMixAudio.RemoveEventHandler(inputMix, d);

    sealed class InputRelay
    {
        readonly Action<byte[], int, int> handler;
        readonly ILogger logger;
        public InputRelay(Action<byte[], int, int> handler, ILogger logger) { this.handler = handler; this.logger = logger; }

        // Runs on vatSys's audio capture thread: must never throw back into it.
        public void OnAudio(object sender, EventArgs e)
        {
            try { handler((byte[])InputArgsBuffer.GetValue(e), (int)InputArgsOffset.GetValue(e), (int)InputArgsLength.GetValue(e)); }
            catch (Exception ex) { logger.LogWarning("mic audio failed: {Error}", ex.GetType().Name); }
        }
    }

    /// <summary>Returns null when coord replay can work with this vatSys, otherwise what is missing.</summary>
    public static string? ValidateCoord()
    {
        var missing = new List<string>();
        void Check(object member, string name) { if (member == null) { missing.Add(name); } }
        Check(MumbleInstance, "Mumble.instance");
        Check(MumbleProtocolField, "Mumble.protocol");
        Check(MumbleOutputField, "Mumble.outputProvider");
        Check(MumbleAudioReceived, "MumbleProtocol.AudioReceived");
        Check(MumbleArgsUser, "MumbleAudioReceivedEventArgs.User");
        Check(MumbleArgsAudio, "MumbleAudioReceivedEventArgs.Audio");
        Check(MumbleOutputMixer, "MumbleOutputProvider.mixer");
        if (MumbleArgsUser != null && MumbleArgsUser.FieldType != typeof(MumbleSharp.Model.User))
        {
            missing.Add("User type");
        }

        if (MumbleArgsAudio != null && MumbleArgsAudio.FieldType != typeof(byte[]))
        {
            missing.Add("Audio type");
        }

        if (MumbleOutputMixer != null && MumbleOutputMixer.FieldType != typeof(MixingSampleProvider))
        {
            missing.Add("Mumble mixer type");
        }

        if (MumbleAudioReceived != null && MumbleAudioArgsType != null
            && MumbleAudioReceived.EventHandlerType != typeof(EventHandler<>).MakeGenericType(MumbleAudioArgsType))
        {
            missing.Add("AudioReceived type");
        }

        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    /// <summary>vatSys's Mumble client, or null before vatSys starts its audio.</summary>
    public static object? GetMumble() => MumbleInstance.GetValue(null);

    public static object? GetMumbleProtocol(object mumble) => MumbleProtocolField.GetValue(mumble);

    /// <summary>The mixer feeding the coord output device(s), before vatSys's coord volume.</summary>
    public static MixingSampleProvider? GetMumbleMixer(object mumble) =>
        MumbleOutputMixer.GetValue(MumbleOutputField.GetValue(mumble)) as MixingSampleProvider;

    /// <summary>Subscribes to received coord audio. Returns the delegate to pass to Unsubscribe.</summary>
    public static Delegate SubscribeCoordAudio(object protocol, Action<MumbleSharp.Model.User, byte[]> handler, ILogger logger)
    {
        var relay = new CoordRelay(handler, logger);
        var d = Delegate.CreateDelegate(MumbleAudioReceived.EventHandlerType, relay,
            typeof(CoordRelay).GetMethod(nameof(CoordRelay.OnAudio)));
        MumbleAudioReceived.AddEventHandler(protocol, d);
        return d;
    }

    public static void UnsubscribeCoordAudio(object protocol, Delegate d) => MumbleAudioReceived.RemoveEventHandler(protocol, d);

    sealed class CoordRelay
    {
        readonly Action<MumbleSharp.Model.User, byte[]> handler;
        readonly ILogger logger;
        public CoordRelay(Action<MumbleSharp.Model.User, byte[]> handler, ILogger logger) { this.handler = handler; this.logger = logger; }

        // Runs on vatSys's Mumble thread: must never throw back into it.
        public void OnAudio(object sender, EventArgs e)
        {
            try { handler((MumbleSharp.Model.User)MumbleArgsUser.GetValue(e), (byte[])MumbleArgsAudio.GetValue(e)); }
            catch (Exception ex) { logger.LogWarning("coord audio failed: {Error}", ex.GetType().Name); }
        }
    }

    public static string VatSysVersion => VatSysAssembly.GetName().Version?.ToString() ?? "?";

    /// <summary>Returns null when everything this plugin relies on is present, otherwise what is missing.</summary>
    public static string? Validate()
    {
        var missing = new List<string>();
        void Check(object member, string name) { if (member == null) { missing.Add(name); } }

        Check(AfvInstance, "AFV.instance");
        Check(AfvClient, "AFV.Client");
        Check(AfvMainIndex, "AFV.MainSoundcardIndex");
        Check(SoundcardProvider, "Soundcard.soundcardSampleProvider");
        Check(SspMixer, "SoundcardSampleProvider.mixer");
        Check(SspReceivers, "SoundcardSampleProvider.receiverInputs");
        Check(MixerSources, "MixingSampleProvider.sources");
        Check(DicStart, "DirectInputCapture.Start");
        Check(DicStop, "DirectInputCapture.Stop");
        Check(DicMapInput, "DirectInputCapture.MapInput");
        Check(InputMapSerialize, "InputMap.Serialize");
        Check(MmiMainForm, "MMI.MainForm");

        if (AfvClient != null && !typeof(UserClient).IsAssignableFrom(AfvClient.FieldType))
        {
            missing.Add("AFV.Client type");
        }

        if (SspMixer != null && SspMixer.FieldType != typeof(MixingSampleProvider))
        {
            missing.Add("mixer type");
        }

        if (SspReceivers != null && SspReceivers.FieldType != typeof(ConcurrentDictionary<ushort, ReceiverSampleProvider>))
        {
            missing.Add("receiverInputs type");
        }

        if (MixerSources != null && MixerSources.FieldType != typeof(List<ISampleProvider>))
        {
            missing.Add("sources type");
        }

        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    /// <summary>The main soundcard's receive mixer, or null while AFV isn't running.</summary>
    public static SoundcardSampleProvider? GetSoundcardSampleProvider()
    {
        var afv = AfvInstance.GetValue(null);
        if (afv == null)
        {
            return null;
        }

        if (!(AfvClient.GetValue(afv) is UserClient client) || !client.Started)
        {
            return null;
        }

        var cards = client.Soundcards;
        int index = (int)AfvMainIndex.GetValue(afv);
        if (index < 0 || index >= cards.Length)
        {
            return null;
        }

        return SoundcardProvider.GetValue(cards[index]) as SoundcardSampleProvider;
    }

    public static MixingSampleProvider GetMixer(SoundcardSampleProvider ssp) => (MixingSampleProvider)SspMixer.GetValue(ssp);

    public static ConcurrentDictionary<ushort, ReceiverSampleProvider> GetReceivers(SoundcardSampleProvider ssp) =>
        (ConcurrentDictionary<ushort, ReceiverSampleProvider>)SspReceivers.GetValue(ssp);

    /// <summary>The mixer's live input list. Lock on the list itself while changing it (NAudio does the same in Read).</summary>
    public static List<ISampleProvider> GetSources(MixingSampleProvider mixer) => (List<ISampleProvider>)MixerSources.GetValue(mixer);

    public static Form? MainForm => MmiMainForm.GetValue(null) as Form;

    // Optional: vatSys's alert sound output, for handoff tones.
    static readonly FieldInfo AudioInstance = typeof(vatsys.Audio).GetField("Instance", Stat)!;
    static readonly PropertyInfo AudioAlertEngine = typeof(vatsys.Audio).GetProperty("AlertSoundsEngine", Inst)!;
    static readonly PropertyInfo AudioVscsEngine = typeof(vatsys.Audio).GetProperty("VSCSSoundsEngine", Inst)!;
    static readonly PropertyInfo AudioAdditionalDevices = typeof(vatsys.Audio).GetProperty("AdditionalDevices", Inst)!;
    static readonly Type AudioDevicePairType = VatSysAssembly.GetType("vatsys.AudioDevicePair")!;
    static readonly PropertyInfo AudioDevicePairSpeaker = AudioDevicePairType?.GetProperty("Speaker", Inst)!;
    static readonly PropertyInfo AudioDevicePairOutput = AudioDevicePairType?.GetProperty("Output", Inst)!;
    static readonly MethodInfo AudioDeviceExists = VatSysAssembly.GetType("vatsys.AudioDevice")?.GetMethod("Exists", Inst)!;
    static readonly Type CachedSoundType = VatSysAssembly.GetType("vatsys.CachedSound")!;
    static readonly MethodInfo AudioPlayAlertSound = CachedSoundType == null ? null!
        : typeof(vatsys.Audio).GetMethod("PlayAlertSound", Inst, null, new[] { CachedSoundType, typeof(bool) }, null)!;
    static readonly MethodInfo AudioPlayVscsSound = CachedSoundType == null ? null!
        : typeof(vatsys.Audio).GetMethod("PlayVSCSSound", Inst, null, new[] { CachedSoundType, typeof(bool) }, null)!;
    static readonly Type PlaybackEngineType = VatSysAssembly.GetType("vatsys.AudioPlaybackEngine")!;
    static readonly FieldInfo PlaybackEngineFormat = PlaybackEngineType?.GetField("waveFormat", Inst)!;
    // CachedSound only loads from a file; ours is made in memory by filling in its properties' fields.
    static readonly FieldInfo CachedSoundData = CachedSoundType?.GetField("<AudioData>k__BackingField", Inst)!;
    static readonly FieldInfo CachedSoundFormat = CachedSoundType?.GetField("<WaveFormat>k__BackingField", Inst)!;
    static readonly FieldInfo CachedSoundDuration = CachedSoundType?.GetField("<AudioDuration>k__BackingField", Inst)!;

    /// <summary>Returns null when tones can play through vatSys's alert output, otherwise what is missing.</summary>
    public static string? ValidateAlertSound()
    {
        var missing = new List<string>();
        void Check(object member, string name) { if (member == null) { missing.Add(name); } }
        Check(AudioInstance, "Audio.Instance");
        Check(AudioAlertEngine, "Audio.AlertSoundsEngine");
        Check(AudioVscsEngine, "Audio.VSCSSoundsEngine");
        Check(AudioAdditionalDevices, "Audio.AdditionalDevices");
        Check(AudioDevicePairSpeaker, "AudioDevicePair.Speaker");
        Check(AudioDevicePairOutput, "AudioDevicePair.Output");
        Check(AudioDeviceExists, "AudioDevice.Exists");
        Check(AudioPlayAlertSound, "Audio.PlayAlertSound");
        Check(AudioPlayVscsSound, "Audio.PlayVSCSSound");
        Check(PlaybackEngineFormat, "AudioPlaybackEngine.waveFormat");
        Check(CachedSoundData, "CachedSound.AudioData");
        Check(CachedSoundFormat, "CachedSound.WaveFormat");
        Check(CachedSoundDuration, "CachedSound.AudioDuration");
        if (CachedSoundData != null && CachedSoundData.FieldType != typeof(float[]))
        {
            missing.Add("AudioData type");
        }

        if (CachedSoundFormat != null && CachedSoundFormat.FieldType != typeof(WaveFormat))
        {
            missing.Add("WaveFormat type");
        }

        if (CachedSoundDuration != null && CachedSoundDuration.FieldType != typeof(double))
        {
            missing.Add("AudioDuration type");
        }

        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    /// <summary>vatSys's alert mixer format (sounds must match it), or null if it isn't available.</summary>
    public static (int rate, int channels)? GetAlertFormat()
    {
        if (ValidateAlertSound() != null)
        {
            return null;
        }

        var audio = AudioInstance.GetValue(null);
        if (audio == null)
        {
            return null;
        }

        var engine = AlertUsesPrimaryOutput(audio) ? AudioVscsEngine.GetValue(audio) : AudioAlertEngine.GetValue(audio);
        if (engine == null)
        {
            return null;
        }

        if (!(PlaybackEngineFormat.GetValue(engine) is WaveFormat f) || f.SampleRate <= 0 || f.Channels <= 0)
        {
            return null;
        }

        return (f.SampleRate, f.Channels);
    }

    /// <summary>Plays interleaved float samples once through vatSys's alert output.</summary>
    public static void PlayAlertSound(float[] samples, int rate, int channels)
    {
        var audio = AudioInstance.GetValue(null) ?? throw new InvalidOperationException("vatSys audio not started");
        var play = AlertUsesPrimaryOutput(audio) ? AudioPlayVscsSound : AudioPlayAlertSound;
        play.Invoke(audio, new[] { MakeCachedSound(samples, rate, channels), (object)false });
    }

    static bool AlertUsesPrimaryOutput(object audio)
    {
        var devices = AudioAdditionalDevices.GetValue(audio) as System.Collections.IEnumerable;
        var speakerRoutes = new List<bool>();
        if (devices != null)
        {
            foreach (var device in devices)
            {
                if (device == null || !(bool)AudioDevicePairSpeaker.GetValue(device))
                {
                    continue;
                }

                var output = AudioDevicePairOutput.GetValue(device);
                speakerRoutes.Add(output != null && (bool)AudioDeviceExists.Invoke(output, null));
            }
        }
        return ShouldUsePrimaryOutputForAlert(speakerRoutes);
    }

    static bool ShouldUsePrimaryOutputForAlert(IEnumerable<bool> speakerRoutesAvailable)
    {
        bool hasSpeakerRoute = false;
        if (speakerRoutesAvailable == null)
        {
            return false;
        }

        foreach (bool available in speakerRoutesAvailable)
        {
            hasSpeakerRoute = true;
            if (available)
            {
                return false;
            }
        }
        return hasSpeakerRoute;
    }

    /// <summary>A vatSys CachedSound holding these samples (as if loaded from a float WAV file).</summary>
    internal static object MakeCachedSound(float[] samples, int rate, int channels)
    {
        var sound = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(CachedSoundType);
        CachedSoundData.SetValue(sound, samples);
        CachedSoundFormat.SetValue(sound, WaveFormat.CreateIeeeFloatWaveFormat(rate, channels));
        CachedSoundDuration.SetValue(sound, samples.Length / (double)channels / rate); // seconds, as vatSys sets it
        return sound;
    }

    // Optional: the tones vatSys plays as a hotline or coldline rings in (Audio.InboundVSCSLine), which it plays just
    // after it raises the line's StateChanged
    static readonly FieldInfo AudioHotlineTone = typeof(vatsys.Audio).GetField("hotlineTone", Inst)!;
    static readonly FieldInfo AudioColdlineTone = typeof(vatsys.Audio).GetField("coldlineTone", Inst)!;

    /// <summary>
    /// Swaps the tone vatSys plays as a line of this type rings in for silence, and returns what puts it back, or null
    /// if this vatSys has no such tone. UI thread only.
    /// </summary>
    public static Action? SilenceRingTone(vatsys.VSCSLineTypes type)
    {
        var field = type switch
        {
            vatsys.VSCSLineTypes.Hotline => AudioHotlineTone,
            vatsys.VSCSLineTypes.Coldline => AudioColdlineTone,
            _ => null
        };
        if (field == null || field.FieldType != CachedSoundType || CachedSoundData == null || CachedSoundFormat == null
            || CachedSoundDuration == null)
        {
            return null;
        }

        var audio = AudioInstance.GetValue(null);
        if (audio == null || field.GetValue(audio) is not { } tone || CachedSoundFormat.GetValue(tone) is not WaveFormat format)
        {
            return null;
        }

        // In the tone's own format: vatSys's mixer takes only inputs in its format
        var silence = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(CachedSoundType);
        CachedSoundData.SetValue(silence, Array.Empty<float>());
        CachedSoundFormat.SetValue(silence, format);
        CachedSoundDuration.SetValue(silence, 0d);
        field.SetValue(audio, silence);
        return () => field.SetValue(audio, tone);
    }

    // Handoffs: which plans are being handed to or by you.
    /// <summary>Every flight plan vatSys has, and its handoff state. UI thread only.</summary>
    public static List<HandoffTrack> GetHandoffs()
    {
        var result = new List<HandoffTrack>();
        foreach (var fdr in vatsys.FDP2.GetFDRs.ToArray())
        {
            if (fdr == null || string.IsNullOrEmpty(fdr.Callsign))
            {
                continue;
            }

            var state = vatsys.MMI.FindTrack(fdr)?.State;
            result.Add(new HandoffTrack(fdr.Callsign,
                state == vatsys.MMI.HMIStates.HandoverIn, state == vatsys.MMI.HMIStates.HandoverOut, fdr.IsTrackedByMe));
        }
        return result;
    }

    /// <summary>True if Matt's separate Handoff Alert plugin is loaded too.</summary>
    public static bool HandoffAlertPluginLoaded() =>
        AppDomain.CurrentDomain.GetAssemblies().Any(a => string.Equals(a.GetName().Name, "HandoffAlertPlugin", StringComparison.OrdinalIgnoreCase));

    // Optional: vatSys's Request Break (Tools menu), for AFK. Clicking the menu item itself keeps vatSys's
    // tick mark right. If any of this changes, AFK still holds recordings but can't request a break.
    static readonly FieldInfo NetworkInstance = typeof(vatsys.Network).GetField("Instance", Stat)!;
    static readonly PropertyInfo NetworkRequestBreak = typeof(vatsys.Network).GetProperty("RequestBreak", Inst)!;
    static readonly FieldInfo MainFormRequestBreakItem = VatSysAssembly.GetType("vatsys.MainForm")?.GetField("requestBreakToolStripMenuItem", Inst)!;

    /// <summary>Returns null when AFK can use vatSys's Request Break, otherwise what is missing.</summary>
    public static string? ValidateRequestBreak()
    {
        var missing = new List<string>();
        if (NetworkInstance == null)
        {
            missing.Add("Network.Instance");
        }

        if (NetworkRequestBreak == null)
        {
            missing.Add("Network.RequestBreak");
        }

        if (MainFormRequestBreakItem == null)
        {
            missing.Add("MainForm.requestBreakToolStripMenuItem");
        }

        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    /// <summary>Connected as ATC: vatSys only sends a break request then.</summary>
    public static bool CanRequestBreak()
    {
        try { return vatsys.Network.IsConnected && vatsys.Network.IsValidATC; }
        catch { return false; }
    }

    /// <summary>vatSys's Request Break is on.</summary>
    public static bool RequestBreakOn()
    {
        var network = NetworkInstance?.GetValue(null);
        return network != null && NetworkRequestBreak != null && (bool)NetworkRequestBreak.GetValue(network);
    }

    /// <summary>Clicks Tools → Request Break. UI thread only.</summary>
    public static void ToggleRequestBreak()
    {
        if (MainFormRequestBreakItem?.GetValue(MainForm) is ToolStripMenuItem item)
        {
            item.PerformClick();
        }
    }

    public static void StopVatSysInput() => DicStop.Invoke(null, null);

    public static void StartVatSysInput() => DicStart.Invoke(null, null);

    /// <summary>
    /// Waits for the next key / mouse / joystick press using vatSys's own capture routine.
    /// vatSys's input loop must be stopped first. Returns the vatSys-format JSON, or null if cancelled.
    /// </summary>
    public static async Task<string?> MapInputAsync(bool includeJoysticks, CancellationToken token)
    {
        var task = (Task)DicMapInput.Invoke(null, new object[] { includeJoysticks, token });
        await task.ConfigureAwait(false);
        var map = task.GetType().GetProperty("Result").GetValue(task);
        return map == null ? null : (string)InputMapSerialize.Invoke(map, null);
    }

    // Optional: vatSys's one ATIS monitor (Audio.VSCSATISMonitor), for the ATIS monitor keys. vatSys only ever sets it up
    // for the controller's first ATIS, so it is pointed at another as vatSys does in AFV.AddOrUpdateBot: a new monitor at
    // the ATIS, with one transceiver 100 m above the ground. If any of this changes, there are no ATIS monitor keys.
    const double AtisMonitorHeightAglM = 100; // As vatSys's monitor, and the ATIS's own voice
    static readonly FieldInfo NetworkAtis = typeof(vatsys.Network).GetField("Atis", Inst | Stat)!;
    static readonly Type AtisConnectionType = VatSysAssembly.GetType("vatsys.AtisConnection")!;
    static readonly PropertyInfo AtisConnectionCallsign = AtisConnectionType?.GetProperty("Callsign", Inst)!;
    static readonly PropertyInfo AtisConnectionConnected = AtisConnectionType?.GetProperty("Connected", Inst)!;
    static readonly PropertyInfo AtisConnectionPosition = AtisConnectionType?.GetProperty("Position", Inst)!;
    static readonly FieldInfo AtisConnectionFrequency = AtisConnectionType?.GetField("frequency", Inst)!;
    static readonly FieldInfo AfvBotCallsigns = typeof(vatsys.AFV).GetField("atisBotCallsigns", Inst | Stat)!;
    static readonly MethodInfo AtisMonitorSetter = typeof(vatsys.Audio).GetProperty("VSCSATISMonitor", Stat)?.GetSetMethod(true)!;
    static readonly ConstructorInfo FrequencyConstructor = typeof(vatsys.VSCSFrequency)
        .GetConstructor(Inst, null, [typeof(string), typeof(uint)], null)!;
    static readonly PropertyInfo FrequencyStationTransceivers = typeof(vatsys.VSCSFrequency).GetProperty("StationTransceivers", Inst)!;
    static readonly MethodInfo AfvUpdateFrequencies = typeof(vatsys.AFV).GetMethod("UpdateFrequencies", Stat, null, Type.EmptyTypes, null)!;

    /// <summary>Returns null when the ATIS monitor keys can work with this vatSys, otherwise what is missing.</summary>
    public static string? ValidateAtisMonitor()
    {
        var missing = new List<string>();
        if (NetworkInstance == null)
        {
            missing.Add("Network.Instance");
        }

        if (NetworkAtis == null || !NetworkAtis.FieldType.IsArray)
        {
            missing.Add("Network.Atis");
        }

        if (AtisConnectionCallsign?.PropertyType != typeof(string))
        {
            missing.Add("AtisConnection.Callsign");
        }

        if (AtisConnectionConnected?.PropertyType != typeof(bool))
        {
            missing.Add("AtisConnection.Connected");
        }

        if (AtisConnectionPosition?.PropertyType != typeof(vatsys.Coordinate))
        {
            missing.Add("AtisConnection.Position");
        }

        if (AtisConnectionFrequency?.FieldType != typeof(int))
        {
            missing.Add("AtisConnection.frequency");
        }

        if (AfvInstance == null)
        {
            missing.Add("AFV.instance");
        }

        if (AfvBotCallsigns?.FieldType != typeof(string[]))
        {
            missing.Add("AFV.atisBotCallsigns");
        }

        if (AtisMonitorSetter == null)
        {
            missing.Add("Audio.VSCSATISMonitor");
        }

        if (FrequencyConstructor == null)
        {
            missing.Add("VSCSFrequency(string, uint)");
        }

        if (FrequencyStationTransceivers?.PropertyType != typeof(List<GeoVR.Shared.StationTransceiverDto>)
            || FrequencyStationTransceivers.GetSetMethod(true) == null)
        {
            missing.Add("VSCSFrequency.StationTransceivers");
        }

        if (AfvUpdateFrequencies == null)
        {
            missing.Add("AFV.UpdateFrequencies");
        }

        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    /// <summary>One of the controller's ATIS connections to the network.</summary>
    internal sealed record AtisConnection(string Callsign, bool Connected, vatsys.Coordinate? Position, int Frequency);

    /// <summary>The controller's ATIS connections (Network.Atis), by index; null where there is none. UI thread only.</summary>
    public static IReadOnlyList<AtisConnection?> GetAtisConnections()
    {
        var network = NetworkInstance.GetValue(null);
        if (network == null || NetworkAtis.GetValue(network) is not Array array)
        {
            return [];
        }

        var connections = new List<AtisConnection?>(array.Length);
        foreach (var connection in array)
        {
            connections.Add(connection == null || AtisConnectionCallsign.GetValue(connection) is not string callsign
                ? null
                : new AtisConnection(
                    callsign,
                    (bool)AtisConnectionConnected.GetValue(connection),
                    AtisConnectionPosition.GetValue(connection) as vatsys.Coordinate,
                    (int)AtisConnectionFrequency.GetValue(connection)));
        }
        return connections;
    }

    /// <summary>
    /// The callsigns of the controller's ATISes whose voice is on Audio for VATSIM (AFV.atisBotCallsigns), by index; null
    /// where none is. UI thread only.
    /// </summary>
    public static IReadOnlyList<string?> GetAtisBotCallsigns()
    {
        var afv = AfvInstance.GetValue(null);
        return afv != null && AfvBotCallsigns.GetValue(afv) is string[] callsigns ? callsigns.ToArray() : [];
    }

    /// <summary>A monitor for an ATIS, not listening: one transceiver at the ATIS, as vatSys makes its own.</summary>
    public static vatsys.VSCSFrequency NewAtisMonitor(string callsign, uint frequency, double latitude, double longitude)
    {
        var monitor = (vatsys.VSCSFrequency)FrequencyConstructor.Invoke([callsign + " ATIS", frequency]);
        FrequencyStationTransceivers.SetValue(monitor, new List<GeoVR.Shared.StationTransceiverDto>
        {
            new() { HeightAglM = AtisMonitorHeightAglM, LatDeg = latitude, LonDeg = longitude }
        });
        return monitor;
    }

    /// <summary>Sets vatSys's ATIS monitor, which hooks vatSys's handler for its Receive. UI thread only.</summary>
    public static void SetAtisMonitor(vatsys.VSCSFrequency? monitor) => AtisMonitorSetter.Invoke(null, [monitor]);

    /// <summary>Has vatSys send Audio for VATSIM its radios again. UI thread only.</summary>
    public static void UpdateAfvFrequencies() => AfvUpdateFrequencies.Invoke(null, null);

    // Optional: additional frequencies, which are no Audio for VATSIM stations. vatSys makes one as it makes a station's
    // (VSCSFrequency(name, Hz, alias)), here at the transceiver sites of other frequencies, and puts it on the VSCS with its
    // own Audio.AddVSCSFrequency, as for any frequency. If any of this changes, there are no additional frequencies.
    static readonly ConstructorInfo AliasedFrequencyConstructor = typeof(vatsys.VSCSFrequency)
        .GetConstructor(Inst, null, [typeof(string), typeof(uint), typeof(uint)], null)!;
    // The frequency vatSys tells the network for it, and sends its text on (GetFSDFrequency)
    static readonly MethodInfo FrequencyAliasSetter = typeof(vatsys.VSCSFrequency)
        .GetProperty(nameof(vatsys.VSCSFrequency.AliasFrequency), Inst)?.GetSetMethod(true)!;
    static readonly MethodInfo AudioAddFrequency = typeof(vatsys.Audio)
        .GetMethod("AddVSCSFrequency", Inst, null, [typeof(vatsys.VSCSFrequency), typeof(bool)], null)!;

    /// <summary>vatSys's "no frequency" (VSCSFrequency.None), which as an alias means none.</summary>
    public const uint NoFrequency = 199_998_000;

    /// <summary>Returns null when additional frequencies can work with this vatSys, otherwise what is missing.</summary>
    public static string? ValidateAdditionalFrequencies()
    {
        var missing = new List<string>();
        if (AliasedFrequencyConstructor == null)
        {
            missing.Add("VSCSFrequency(string, uint, uint)");
        }

        if (FrequencyStationTransceivers?.PropertyType != typeof(List<GeoVR.Shared.StationTransceiverDto>)
            || FrequencyStationTransceivers.GetGetMethod(true) == null
            || FrequencyStationTransceivers.GetSetMethod(true) == null)
        {
            missing.Add("VSCSFrequency.StationTransceivers");
        }

        if (FrequencyAliasSetter == null)
        {
            missing.Add("VSCSFrequency.AliasFrequency");
        }

        if (AudioInstance?.FieldType != typeof(vatsys.Audio))
        {
            missing.Add("Audio.Instance");
        }

        if (AudioAddFrequency == null)
        {
            missing.Add("Audio.AddVSCSFrequency");
        }

        if (AfvUpdateFrequencies == null)
        {
            missing.Add("AFV.UpdateFrequencies");
        }

        if (FrequencyTransmitChanged?.FieldType != typeof(EventHandler))
        {
            missing.Add("VSCSFrequency.TransmitChanged");
        }

        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    /// <summary>
    /// A frequency that is no Audio for VATSIM station, at every transceiver site of <paramref name="sitesOf"/>, once
    /// each, announced to the network as <paramref name="alias"/>.
    /// </summary>
    public static vatsys.VSCSFrequency NewFrequency(
        string name, uint frequency, uint alias, IEnumerable<vatsys.VSCSFrequency> sitesOf)
    {
        var made = (vatsys.VSCSFrequency)AliasedFrequencyConstructor.Invoke([name, frequency, alias]);
        FrequencyStationTransceivers.SetValue(made, SitesOf(sitesOf));
        return made;
    }

    /// <summary>
    /// Puts the frequency on the VSCS as vatSys's add frequency page does (Audio.AddVSCSFrequency), with vatSys's own
    /// checks and errors (<see cref="VatSysMaxFrequencies"/>, a name already there). vatSys raises VSCSFrequenciesChanged. UI thread
    /// only.
    /// </summary>
    public static void AddToVscs(vatsys.VSCSFrequency frequency)
    {
        var audio = AudioInstance.GetValue(null) ?? throw new InvalidOperationException("vatSys's audio is not started");
        try
        {
            AudioAddFrequency.Invoke(audio, [frequency, false]);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
    }

    // Optional: more frequencies than vatSys takes. Its limit is a check in Audio.AddVSCSFrequency and nothing else: its
    // list, its transceivers and Audio for VATSIM's receivers take any number. So past the limit, the rest of what
    // AddVSCSFrequency does is done here: add to the list under its lock, hook the handlers that tell Audio for VATSIM
    // and the network of its RX and TX, and raise VSCSFrequenciesChanged. If any of this changes, vatSys's limit stays.
    static readonly FieldInfo AudioFrequencies = typeof(vatsys.Audio).GetField("vscsFrequencies", Inst)!;
    static readonly FieldInfo AudioFrequenciesLock = typeof(vatsys.Audio).GetField("vscsLock", Stat)!;
    static readonly FieldInfo AudioFrequenciesChanged = typeof(vatsys.Audio)
        .GetField(nameof(vatsys.Audio.VSCSFrequenciesChanged), Stat)!;
    static readonly MethodInfo AudioReceiveChanged = typeof(vatsys.Audio)
        .GetMethod("Freq_ReceiveChanged", Inst, null, [typeof(object), typeof(EventArgs)], null)!;
    static readonly MethodInfo AudioTransmitChanged = typeof(vatsys.Audio)
        .GetMethod("Freq_TransmitChanged", Inst, null, [typeof(object), typeof(EventArgs)], null)!;
    static readonly MethodInfo AfvLookUpFrequencies = typeof(vatsys.AFV)
        .GetMethod("GetVSCSFrequencies", Stat, null, [typeof(string), typeof(bool), typeof(bool)], null)!;

    /// <summary>The most frequencies Audio.AddVSCSFrequency takes (Audio.MAX_FREQ_COUNT).</summary>
    public const int VatSysMaxFrequencies = 8;

    /// <summary>Returns null when vatSys can be given more frequencies than it takes, otherwise what is missing.</summary>
    public static string? ValidateAddPastLimit()
    {
        var missing = new List<string>();
        if (AudioInstance?.FieldType != typeof(vatsys.Audio))
        {
            missing.Add("Audio.Instance");
        }

        if (AudioAddFrequency == null)
        {
            missing.Add("Audio.AddVSCSFrequency");
        }

        if (AudioFrequencies?.FieldType != typeof(List<vatsys.VSCSFrequency>))
        {
            missing.Add("Audio.vscsFrequencies");
        }

        if (AudioFrequenciesLock?.FieldType != typeof(object))
        {
            missing.Add("Audio.vscsLock");
        }

        if (AudioFrequenciesChanged?.FieldType != typeof(EventHandler))
        {
            missing.Add("Audio.VSCSFrequenciesChanged");
        }

        if (AudioReceiveChanged == null)
        {
            missing.Add("Audio.Freq_ReceiveChanged");
        }

        if (AudioTransmitChanged == null)
        {
            missing.Add("Audio.Freq_TransmitChanged");
        }

        if (AfvLookUpFrequencies?.ReturnType != typeof(Task<List<vatsys.VSCSFrequency>>))
        {
            missing.Add("AFV.GetVSCSFrequencies");
        }

        if (FrequencyStationTransceivers?.PropertyType != typeof(List<GeoVR.Shared.StationTransceiverDto>)
            || FrequencyStationTransceivers.GetGetMethod(true) == null)
        {
            missing.Add("VSCSFrequency.StationTransceivers");
        }

        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    /// <summary>
    /// Looks up a station's frequencies, with their transceiver sites, as vatSys's add frequency page does before it adds
    /// them. vatSys shows its own error if there is no such station.
    /// </summary>
    public static Task<List<vatsys.VSCSFrequency>> LookUpFrequencies(string station, bool group) =>
        (Task<List<vatsys.VSCSFrequency>>)AfvLookUpFrequencies.Invoke(null, [station, group, false]);

    /// <summary>
    /// Puts the frequency on the VSCS as Audio.AddVSCSFrequency does, however many are there already. As there, one
    /// whose name is on the VSCS already is left out, and one with no transceiver sites is refused with vatSys's error.
    /// Returns the exceptions of VSCSFrequenciesChanged handlers that failed. UI thread only.
    /// </summary>
    public static IReadOnlyList<Exception> AddToVscsPastLimit(vatsys.VSCSFrequency frequency)
    {
        var audio = AudioInstance.GetValue(null) ?? throw new InvalidOperationException("vatSys's audio is not started");
        if (!HasSites([frequency]))
        {
            vatsys.Errors.Add(new Exception("No tranceivers exist"), "AFV");
            return [];
        }

        var onReceiveChanged = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), audio, AudioReceiveChanged);
        var onTransmitChanged = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), audio, AudioTransmitChanged);
        lock (AudioFrequenciesLock.GetValue(null))
        {
            var frequencies = (List<vatsys.VSCSFrequency>)AudioFrequencies.GetValue(audio);
            if (frequencies.Any(f => f.Name == frequency.Name))
            {
                return [];
            }

            frequencies.Add(frequency);
        }

        frequency.ReceiveChanged += onReceiveChanged;
        frequency.TransmitChanged += onTransmitChanged;
        return Raise(AudioFrequenciesChanged.GetValue(null) as EventHandler, audio);
    }

    /// <summary>Whether the frequencies have any transceiver site.</summary>
    public static bool HasSites(IEnumerable<vatsys.VSCSFrequency> frequencies) =>
        frequencies.Any(f => GetSites(f).Count > 0);

    /// <summary>
    /// Moves the frequency to every transceiver site of <paramref name="sitesOf"/>, once each. Returns whether they
    /// changed: then call <see cref="UpdateAfvFrequencies"/>.
    /// </summary>
    public static bool ShareSites(vatsys.VSCSFrequency frequency, IEnumerable<vatsys.VSCSFrequency> sitesOf)
    {
        var sites = SitesOf(sitesOf);
        if (GetSites(frequency).Select(SiteKey).SequenceEqual(sites.Select(SiteKey)))
        {
            return false;
        }

        FrequencyStationTransceivers.SetValue(frequency, sites);
        return true;
    }

    static List<GeoVR.Shared.StationTransceiverDto> GetSites(vatsys.VSCSFrequency frequency) =>
        FrequencyStationTransceivers.GetValue(frequency) as List<GeoVR.Shared.StationTransceiverDto> ?? [];

    // Copies, so that vatSys never shares one between frequencies
    static List<GeoVR.Shared.StationTransceiverDto> SitesOf(IEnumerable<vatsys.VSCSFrequency> frequencies)
    {
        var sites = new List<GeoVR.Shared.StationTransceiverDto>();
        var seen = new HashSet<(double, double, double, double)>();
        foreach (var site in frequencies.SelectMany(GetSites))
        {
            if (site == null || !seen.Add(SiteKey(site)))
            {
                continue;
            }

            sites.Add(new GeoVR.Shared.StationTransceiverDto
            {
                ID = site.ID,
                Name = site.Name,
                LatDeg = site.LatDeg,
                LonDeg = site.LonDeg,
                HeightMslM = site.HeightMslM,
                HeightAglM = site.HeightAglM
            });
        }

        return sites;
    }

    static (double, double, double, double) SiteKey(GeoVR.Shared.StationTransceiverDto site) => (
        Math.Round(site.LatDeg, 6),
        Math.Round(site.LonDeg, 6),
        Math.Round(site.HeightMslM, 1),
        Math.Round(site.HeightAglM, 1));

    public static void SetAlias(vatsys.VSCSFrequency frequency, uint alias) => FrequencyAliasSetter.Invoke(frequency, [alias]);

    // Optional: transmitting on one frequency alone, which switches TX on every frequency in one change. If this changes,
    // there is no transmitting on one frequency alone.
    // Transmit's own field, and the delegate of its TransmitChanged event: the setter is no more than the two
    static readonly FieldInfo FrequencyTransmitField = typeof(vatsys.VSCSFrequency).GetField("transmit", Inst)!;
    static readonly FieldInfo FrequencyTransmitChanged = typeof(vatsys.VSCSFrequency).GetField("TransmitChanged", Inst)!;

    /// <summary>Returns null when TX can be switched in one change with this vatSys, otherwise what is missing.</summary>
    public static string? ValidateSwitchTransmit()
    {
        var missing = new List<string>();
        if (FrequencyTransmitField?.FieldType != typeof(bool))
        {
            missing.Add("VSCSFrequency.transmit");
        }

        if (FrequencyTransmitChanged?.FieldType != typeof(EventHandler))
        {
            missing.Add("VSCSFrequency.TransmitChanged");
        }

        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    /// <summary>
    /// Sets TX on the frequencies as one change: every field first, and only then the events, so that what vatSys does
    /// on each (Audio for VATSIM's transceivers, the network's frequencies) only ever sees the final state. Returns the
    /// exceptions of handlers that failed: every event is raised, whatever fails. UI thread only.
    /// </summary>
    public static IReadOnlyList<Exception> SetTransmit(
        IReadOnlyCollection<(vatsys.VSCSFrequency Frequency, bool IsTransmitOn)> changes)
    {
        var changed = changes.Where(c => c.Frequency.Transmit != c.IsTransmitOn).ToList();
        foreach (var (frequency, isTransmitOn) in changed)
        {
            FrequencyTransmitField.SetValue(frequency, isTransmitOn);
        }

        return changed.SelectMany(c => RaiseTransmitChanged(c.Frequency)).ToList();
    }

    /// <summary>
    /// Raises the frequency's TransmitChanged though TX has not changed, so that vatSys tells Audio for VATSIM and the
    /// network again (after its alias changed). Returns the exceptions of handlers that failed: every handler is called,
    /// whatever fails. UI thread only.
    /// </summary>
    public static IReadOnlyList<Exception> RaiseTransmitChanged(vatsys.VSCSFrequency frequency) =>
        Raise(FrequencyTransmitChanged.GetValue(frequency) as EventHandler, frequency);

    // Calls every handler of the event, whatever fails, and returns the exceptions of those that did
    static IReadOnlyList<Exception> Raise(EventHandler? handlers, object sender)
    {
        if (handlers is null)
        {
            return [];
        }

        var errors = new List<Exception>();
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler>())
        {
            try
            {
                handler(sender, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        }

        return errors;
    }
}
