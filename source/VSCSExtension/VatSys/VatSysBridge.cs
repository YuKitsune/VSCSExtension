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
internal static class VatSysBridge
{
    private const BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const BindingFlags Stat = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    private static readonly Assembly VatSysAssembly = typeof(vatsys.AFV).Assembly;

    // AFV audio path: AFV.instance -> Client -> Soundcards[MainSoundcardIndex] -> soundcardSampleProvider -> mixer / receiverInputs
    private static readonly FieldInfo AfvInstance = typeof(vatsys.AFV).GetField("instance", Stat)!;
    private static readonly FieldInfo AfvClient = typeof(vatsys.AFV).GetField("Client", Inst)!;
    private static readonly FieldInfo AfvMainIndex = typeof(vatsys.AFV).GetField("MainSoundcardIndex", Inst)!;
    private static readonly FieldInfo SoundcardProvider = typeof(Soundcard).GetField("soundcardSampleProvider", Inst)!;
    internal static readonly FieldInfo SspMixer = typeof(SoundcardSampleProvider).GetField("mixer", Inst)!;
    internal static readonly FieldInfo SspReceivers = typeof(SoundcardSampleProvider).GetField("receiverInputs", Inst)!;
    internal static readonly FieldInfo MixerSources = typeof(MixingSampleProvider).GetField("sources", Inst)!;

    // Input mapping, reused so the Replay key captures exactly like PTT.
    private static readonly Type DirectInputCaptureType = VatSysAssembly.GetType("vatsys.DirectInputCapture")!;
    private static readonly MethodInfo DicStart = DirectInputCaptureType?.GetMethod("Start", Stat)!;
    private static readonly MethodInfo DicStop = DirectInputCaptureType?.GetMethod("Stop", Stat)!;
    private static readonly MethodInfo DicMapInput = DirectInputCaptureType?.GetMethod("MapInput", Stat)!;
    private static readonly Type InputMapType = VatSysAssembly.GetType("vatsys.InputMap")!;
    private static readonly MethodInfo InputMapSerialize = InputMapType?.GetMethod("Serialize", Inst, null, Type.EmptyTypes, null)!;
    private static readonly FieldInfo MmiMainForm = typeof(vatsys.MMI).GetField("MainForm", Stat)!;

    // Coordination (hotline/coldline) audio: vatSys's own Mumble client. Optional: if any of this
    // changes, only coord replay is switched off (see ValidateCoord).
    private static readonly Type MumbleType = VatSysAssembly.GetType("vatsys.Mumble")!;
    private static readonly FieldInfo MumbleInstance = MumbleType?.GetField("instance", Stat)!;
    private static readonly FieldInfo MumbleProtocolField = MumbleType?.GetField("protocol", Inst)!;
    private static readonly FieldInfo MumbleOutputField = MumbleType?.GetField("outputProvider", Inst)!;
    private static readonly Type MumbleProtocolType = VatSysAssembly.GetType("vatsys.MumbleProtocol")!;
    private static readonly EventInfo MumbleAudioReceived = MumbleProtocolType?.GetEvent("AudioReceived", Inst)!;
    private static readonly Type MumbleAudioArgsType = VatSysAssembly.GetType("vatsys.MumbleAudioReceivedEventArgs")!;
    private static readonly FieldInfo MumbleArgsUser = MumbleAudioArgsType?.GetField("User", Inst)!;
    private static readonly FieldInfo MumbleArgsAudio = MumbleAudioArgsType?.GetField("Audio", Inst)!;
    private static readonly Type MumbleOutputType = VatSysAssembly.GetType("vatsys.MumbleOutputProvider")!;
    private static readonly FieldInfo MumbleOutputMixer = MumbleOutputType?.GetField("mixer", Inst)!;

    // Your own mic: vatSys's AFV input (sent while PTT is held) and its coord input (sent on
    // open lines). Optional: if any of this changes, only recording your own voice switches off.
    private static readonly FieldInfo AfvInputMix = typeof(vatsys.AFV).GetField("inputMix", Inst)!;
    private static readonly FieldInfo MumbleAudioIn = MumbleType?.GetField("audioIn", Inst)!;
    private static readonly FieldInfo MumbleTargets = MumbleType?.GetField("targetSessionIds", Inst)!;
    private static readonly PropertyInfo MumbleIsConnected = MumbleType?.GetProperty("IsConnected", Stat)!;
    private static readonly PropertyInfo MumbleSelfMute = MumbleType?.GetProperty("SelfMute", Stat)!;
    private static readonly Type InputMixType = VatSysAssembly.GetType("vatsys.InputMix")!;
    private static readonly EventInfo InputMixAudio = InputMixType?.GetEvent("AudioAvailable", Inst)!;
    private static readonly Type InputArgsType = VatSysAssembly.GetType("vatsys.InputAudioAvailableEventArgs")!;
    private static readonly PropertyInfo InputArgsBuffer = InputArgsType?.GetProperty("Buffer", Inst)!;
    private static readonly PropertyInfo InputArgsOffset = InputArgsType?.GetProperty("Offset", Inst)!;
    private static readonly PropertyInfo InputArgsLength = InputArgsType?.GetProperty("Length", Inst)!;

    /// <summary>Returns null when your own mic can be recorded with this vatSys, otherwise what is missing.</summary>
    public static string? ValidateMic()
    {
        var missing = new List<string>();
        void Check(object member, string name) { if (member == null) missing.Add(name); }
        Check(AfvInputMix, "AFV.inputMix");
        Check(MumbleAudioIn, "Mumble.audioIn");
        Check(MumbleTargets, "Mumble.targetSessionIds");
        Check(MumbleIsConnected, "Mumble.IsConnected");
        Check(MumbleSelfMute, "Mumble.SelfMute");
        Check(InputMixAudio, "InputMix.AudioAvailable");
        Check(InputArgsBuffer, "InputAudioAvailableEventArgs.Buffer");
        Check(InputArgsOffset, "InputAudioAvailableEventArgs.Offset");
        Check(InputArgsLength, "InputAudioAvailableEventArgs.Length");
        if (AfvInputMix != null && AfvInputMix.FieldType != InputMixType) missing.Add("AFV.inputMix type");
        if (MumbleAudioIn != null && MumbleAudioIn.FieldType != InputMixType) missing.Add("Mumble.audioIn type");
        if (MumbleTargets != null && !typeof(System.Collections.ICollection).IsAssignableFrom(MumbleTargets.FieldType)) missing.Add("targetSessionIds type");
        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    // Adding a source to vatSys's mic mixer (for the mains background noise). Optional: if missing, only the noise is off.
    private static readonly MethodInfo InputMixAdd = InputMixType?.GetMethod("AddMixerInput", Inst, null, new[] { typeof(NAudio.Wave.ISampleProvider) }, null)!;
    private static readonly MethodInfo InputMixRemove = InputMixType?.GetMethod("RemoveMixerInput", Inst, null, new[] { typeof(NAudio.Wave.ISampleProvider) }, null)!;
    private static readonly PropertyInfo InputMixFormat = InputMixType?.GetProperty("WaveFormat", Inst)!;

    /// <summary>Returns null when a source can be mixed into your mic with this vatSys, otherwise what is missing.</summary>
    public static string? ValidateMicMixer()
    {
        var missing = new List<string>();
        if (InputMixAdd == null) missing.Add("InputMix.AddMixerInput");
        if (InputMixRemove == null) missing.Add("InputMix.RemoveMixerInput");
        if (InputMixFormat == null || InputMixFormat.PropertyType != typeof(NAudio.Wave.WaveFormat)) missing.Add("InputMix.WaveFormat");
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
        if (mumble == null) return false;
        if (!(bool)MumbleIsConnected.GetValue(null) || (bool)MumbleSelfMute.GetValue(null)) return false;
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

    private sealed class InputRelay
    {
        private readonly Action<byte[], int, int> handler;
        private readonly ILogger logger;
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
        void Check(object member, string name) { if (member == null) missing.Add(name); }
        Check(MumbleInstance, "Mumble.instance");
        Check(MumbleProtocolField, "Mumble.protocol");
        Check(MumbleOutputField, "Mumble.outputProvider");
        Check(MumbleAudioReceived, "MumbleProtocol.AudioReceived");
        Check(MumbleArgsUser, "MumbleAudioReceivedEventArgs.User");
        Check(MumbleArgsAudio, "MumbleAudioReceivedEventArgs.Audio");
        Check(MumbleOutputMixer, "MumbleOutputProvider.mixer");
        if (MumbleArgsUser != null && MumbleArgsUser.FieldType != typeof(MumbleSharp.Model.User)) missing.Add("User type");
        if (MumbleArgsAudio != null && MumbleArgsAudio.FieldType != typeof(byte[])) missing.Add("Audio type");
        if (MumbleOutputMixer != null && MumbleOutputMixer.FieldType != typeof(MixingSampleProvider)) missing.Add("Mumble mixer type");
        if (MumbleAudioReceived != null && MumbleAudioArgsType != null
            && MumbleAudioReceived.EventHandlerType != typeof(EventHandler<>).MakeGenericType(MumbleAudioArgsType)) missing.Add("AudioReceived type");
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

    private sealed class CoordRelay
    {
        private readonly Action<MumbleSharp.Model.User, byte[]> handler;
        private readonly ILogger logger;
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
        void Check(object member, string name) { if (member == null) missing.Add(name); }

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

        if (AfvClient != null && !typeof(UserClient).IsAssignableFrom(AfvClient.FieldType)) missing.Add("AFV.Client type");
        if (SspMixer != null && SspMixer.FieldType != typeof(MixingSampleProvider)) missing.Add("mixer type");
        if (SspReceivers != null && SspReceivers.FieldType != typeof(ConcurrentDictionary<ushort, ReceiverSampleProvider>)) missing.Add("receiverInputs type");
        if (MixerSources != null && MixerSources.FieldType != typeof(List<ISampleProvider>)) missing.Add("sources type");

        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    /// <summary>The main soundcard's receive mixer, or null while AFV isn't running.</summary>
    public static SoundcardSampleProvider? GetSoundcardSampleProvider()
    {
        var afv = AfvInstance.GetValue(null);
        if (afv == null) return null;
        if (!(AfvClient.GetValue(afv) is UserClient client) || !client.Started) return null;
        var cards = client.Soundcards;
        int index = (int)AfvMainIndex.GetValue(afv);
        if (index < 0 || index >= cards.Length) return null;
        return SoundcardProvider.GetValue(cards[index]) as SoundcardSampleProvider;
    }

    public static MixingSampleProvider GetMixer(SoundcardSampleProvider ssp) => (MixingSampleProvider)SspMixer.GetValue(ssp);

    public static ConcurrentDictionary<ushort, ReceiverSampleProvider> GetReceivers(SoundcardSampleProvider ssp) =>
        (ConcurrentDictionary<ushort, ReceiverSampleProvider>)SspReceivers.GetValue(ssp);

    /// <summary>The mixer's live input list. Lock on the list itself while changing it (NAudio does the same in Read).</summary>
    public static List<ISampleProvider> GetSources(MixingSampleProvider mixer) => (List<ISampleProvider>)MixerSources.GetValue(mixer);

    public static Form? MainForm => MmiMainForm.GetValue(null) as Form;

    // Optional: vatSys's alert sound output, for handoff tones.
    private static readonly FieldInfo AudioInstance = typeof(vatsys.Audio).GetField("Instance", Stat)!;
    private static readonly PropertyInfo AudioAlertEngine = typeof(vatsys.Audio).GetProperty("AlertSoundsEngine", Inst)!;
    private static readonly PropertyInfo AudioVscsEngine = typeof(vatsys.Audio).GetProperty("VSCSSoundsEngine", Inst)!;
    private static readonly PropertyInfo AudioAdditionalDevices = typeof(vatsys.Audio).GetProperty("AdditionalDevices", Inst)!;
    private static readonly Type AudioDevicePairType = VatSysAssembly.GetType("vatsys.AudioDevicePair")!;
    private static readonly PropertyInfo AudioDevicePairSpeaker = AudioDevicePairType?.GetProperty("Speaker", Inst)!;
    private static readonly PropertyInfo AudioDevicePairOutput = AudioDevicePairType?.GetProperty("Output", Inst)!;
    private static readonly MethodInfo AudioDeviceExists = VatSysAssembly.GetType("vatsys.AudioDevice")?.GetMethod("Exists", Inst)!;
    private static readonly Type CachedSoundType = VatSysAssembly.GetType("vatsys.CachedSound")!;
    private static readonly MethodInfo AudioPlayAlertSound = CachedSoundType == null ? null!
        : typeof(vatsys.Audio).GetMethod("PlayAlertSound", Inst, null, new[] { CachedSoundType, typeof(bool) }, null)!;
    private static readonly MethodInfo AudioPlayVscsSound = CachedSoundType == null ? null!
        : typeof(vatsys.Audio).GetMethod("PlayVSCSSound", Inst, null, new[] { CachedSoundType, typeof(bool) }, null)!;
    private static readonly Type PlaybackEngineType = VatSysAssembly.GetType("vatsys.AudioPlaybackEngine")!;
    private static readonly FieldInfo PlaybackEngineFormat = PlaybackEngineType?.GetField("waveFormat", Inst)!;
    // CachedSound only loads from a file; ours is made in memory by filling in its properties' fields.
    private static readonly FieldInfo CachedSoundData = CachedSoundType?.GetField("<AudioData>k__BackingField", Inst)!;
    private static readonly FieldInfo CachedSoundFormat = CachedSoundType?.GetField("<WaveFormat>k__BackingField", Inst)!;
    private static readonly FieldInfo CachedSoundDuration = CachedSoundType?.GetField("<AudioDuration>k__BackingField", Inst)!;

    /// <summary>Returns null when tones can play through vatSys's alert output, otherwise what is missing.</summary>
    public static string? ValidateAlertSound()
    {
        var missing = new List<string>();
        void Check(object member, string name) { if (member == null) missing.Add(name); }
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
        if (CachedSoundData != null && CachedSoundData.FieldType != typeof(float[])) missing.Add("AudioData type");
        if (CachedSoundFormat != null && CachedSoundFormat.FieldType != typeof(WaveFormat)) missing.Add("WaveFormat type");
        if (CachedSoundDuration != null && CachedSoundDuration.FieldType != typeof(double)) missing.Add("AudioDuration type");
        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    /// <summary>vatSys's alert mixer format (sounds must match it), or null if it isn't available.</summary>
    public static (int rate, int channels)? GetAlertFormat()
    {
        if (ValidateAlertSound() != null) return null;
        var audio = AudioInstance.GetValue(null);
        if (audio == null) return null;
        var engine = AlertUsesPrimaryOutput(audio) ? AudioVscsEngine.GetValue(audio) : AudioAlertEngine.GetValue(audio);
        if (engine == null) return null;
        if (!(PlaybackEngineFormat.GetValue(engine) is WaveFormat f) || f.SampleRate <= 0 || f.Channels <= 0) return null;
        return (f.SampleRate, f.Channels);
    }

    /// <summary>Plays interleaved float samples once through vatSys's alert output.</summary>
    public static void PlayAlertSound(float[] samples, int rate, int channels)
    {
        var audio = AudioInstance.GetValue(null) ?? throw new InvalidOperationException("vatSys audio not started");
        var play = AlertUsesPrimaryOutput(audio) ? AudioPlayVscsSound : AudioPlayAlertSound;
        play.Invoke(audio, new[] { MakeCachedSound(samples, rate, channels), (object)false });
    }

    private static bool AlertUsesPrimaryOutput(object audio)
    {
        var devices = AudioAdditionalDevices.GetValue(audio) as System.Collections.IEnumerable;
        var speakerRoutes = new List<bool>();
        if (devices != null)
        {
            foreach (var device in devices)
            {
                if (device == null || !(bool)AudioDevicePairSpeaker.GetValue(device)) continue;
                var output = AudioDevicePairOutput.GetValue(device);
                speakerRoutes.Add(output != null && (bool)AudioDeviceExists.Invoke(output, null));
            }
        }
        return ShouldUsePrimaryOutputForAlert(speakerRoutes);
    }

    private static bool ShouldUsePrimaryOutputForAlert(IEnumerable<bool> speakerRoutesAvailable)
    {
        bool hasSpeakerRoute = false;
        if (speakerRoutesAvailable == null) return false;
        foreach (bool available in speakerRoutesAvailable)
        {
            hasSpeakerRoute = true;
            if (available) return false;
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

    // Handoffs: which plans are being handed to or by you.
    /// <summary>Every flight plan vatSys has, and its handoff state. UI thread only.</summary>
    public static List<HandoffTrack> GetHandoffs()
    {
        var result = new List<HandoffTrack>();
        foreach (var fdr in vatsys.FDP2.GetFDRs.ToArray())
        {
            if (fdr == null || string.IsNullOrEmpty(fdr.Callsign)) continue;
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
    private static readonly FieldInfo NetworkInstance = typeof(vatsys.Network).GetField("Instance", Stat)!;
    private static readonly PropertyInfo NetworkRequestBreak = typeof(vatsys.Network).GetProperty("RequestBreak", Inst)!;
    private static readonly FieldInfo MainFormRequestBreakItem = VatSysAssembly.GetType("vatsys.MainForm")?.GetField("requestBreakToolStripMenuItem", Inst)!;

    /// <summary>Returns null when AFK can use vatSys's Request Break, otherwise what is missing.</summary>
    public static string? ValidateRequestBreak()
    {
        var missing = new List<string>();
        if (NetworkInstance == null) missing.Add("Network.Instance");
        if (NetworkRequestBreak == null) missing.Add("Network.RequestBreak");
        if (MainFormRequestBreakItem == null) missing.Add("MainForm.requestBreakToolStripMenuItem");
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
        if (MainFormRequestBreakItem?.GetValue(MainForm) is ToolStripMenuItem item) item.PerformClick();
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
    private const double AtisMonitorHeightAglM = 100; // As vatSys's monitor, and the ATIS's own voice
    private static readonly FieldInfo NetworkAtis = typeof(vatsys.Network).GetField("Atis", Inst | Stat)!;
    private static readonly Type AtisConnectionType = VatSysAssembly.GetType("vatsys.AtisConnection")!;
    private static readonly PropertyInfo AtisConnectionCallsign = AtisConnectionType?.GetProperty("Callsign", Inst)!;
    private static readonly PropertyInfo AtisConnectionConnected = AtisConnectionType?.GetProperty("Connected", Inst)!;
    private static readonly PropertyInfo AtisConnectionPosition = AtisConnectionType?.GetProperty("Position", Inst)!;
    private static readonly FieldInfo AtisConnectionFrequency = AtisConnectionType?.GetField("frequency", Inst)!;
    private static readonly FieldInfo AfvBotCallsigns = typeof(vatsys.AFV).GetField("atisBotCallsigns", Inst | Stat)!;
    private static readonly MethodInfo AtisMonitorSetter = typeof(vatsys.Audio).GetProperty("VSCSATISMonitor", Stat)?.GetSetMethod(true)!;
    private static readonly ConstructorInfo FrequencyConstructor = typeof(vatsys.VSCSFrequency)
        .GetConstructor(Inst, null, [typeof(string), typeof(uint)], null)!;
    private static readonly PropertyInfo FrequencyStationTransceivers = typeof(vatsys.VSCSFrequency).GetProperty("StationTransceivers", Inst)!;
    private static readonly MethodInfo AfvUpdateFrequencies = typeof(vatsys.AFV).GetMethod("UpdateFrequencies", Stat, null, Type.EmptyTypes, null)!;

    /// <summary>Returns null when the ATIS monitor keys can work with this vatSys, otherwise what is missing.</summary>
    public static string? ValidateAtisMonitor()
    {
        var missing = new List<string>();
        if (NetworkInstance == null) missing.Add("Network.Instance");
        if (NetworkAtis == null || !NetworkAtis.FieldType.IsArray) missing.Add("Network.Atis");
        if (AtisConnectionCallsign?.PropertyType != typeof(string)) missing.Add("AtisConnection.Callsign");
        if (AtisConnectionConnected?.PropertyType != typeof(bool)) missing.Add("AtisConnection.Connected");
        if (AtisConnectionPosition?.PropertyType != typeof(vatsys.Coordinate)) missing.Add("AtisConnection.Position");
        if (AtisConnectionFrequency?.FieldType != typeof(int)) missing.Add("AtisConnection.frequency");
        if (AfvInstance == null) missing.Add("AFV.instance");
        if (AfvBotCallsigns?.FieldType != typeof(string[])) missing.Add("AFV.atisBotCallsigns");
        if (AtisMonitorSetter == null) missing.Add("Audio.VSCSATISMonitor");
        if (FrequencyConstructor == null) missing.Add("VSCSFrequency(string, uint)");
        if (FrequencyStationTransceivers?.PropertyType != typeof(List<GeoVR.Shared.StationTransceiverDto>)
            || FrequencyStationTransceivers.GetSetMethod(true) == null) missing.Add("VSCSFrequency.StationTransceivers");
        if (AfvUpdateFrequencies == null) missing.Add("AFV.UpdateFrequencies");
        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    /// <summary>One of the controller's ATIS connections to the network.</summary>
    internal sealed record AtisConnection(string Callsign, bool Connected, vatsys.Coordinate? Position, int Frequency);

    /// <summary>The controller's ATIS connections (Network.Atis), by index; null where there is none. UI thread only.</summary>
    public static IReadOnlyList<AtisConnection?> GetAtisConnections()
    {
        var network = NetworkInstance.GetValue(null);
        if (network == null || NetworkAtis.GetValue(network) is not Array array) return [];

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

    // Optional: Guard and Unicom, and holding a Tx key. Guard and Unicom are frequencies vatSys makes as it makes an Audio
    // for VATSIM station's (VSCSFrequency(name, Hz, alias)), at the transceiver sites of the controller's own
    // frequencies. Every frequency is put on the VSCS as Audio.AddVSCSFrequency does, but with only the controller's own
    // counting toward its 8. Holding a Tx key switches TX on every frequency in one change. If any of this changes, there
    // is no Guard or Unicom and no holding a Tx key.

    /// <summary>The most frequencies vatSys takes (Audio.MAX_FREQ_COUNT): its AddVSCSFrequency refuses more.</summary>
    public const int MaxFrequencies = 8;

    /// <summary>vatSys's "no frequency" (VSCSFrequency.None), which as an alias means none.</summary>
    public const uint NoFrequency = 199_998_000;

    private static readonly ConstructorInfo AliasedFrequencyConstructor = typeof(vatsys.VSCSFrequency)
        .GetConstructor(Inst, null, [typeof(string), typeof(uint), typeof(uint)], null)!;
    // The frequency vatSys tells the network for it, and sends its text on (GetFSDFrequency)
    private static readonly MethodInfo FrequencyAliasSetter = typeof(vatsys.VSCSFrequency)
        .GetProperty(nameof(vatsys.VSCSFrequency.AliasFrequency), Inst)?.GetSetMethod(true)!;
    // Transmit's own field, and the delegate of its TransmitChanged event: the setter is no more than the two
    private static readonly FieldInfo FrequencyTransmitField = typeof(vatsys.VSCSFrequency).GetField("transmit", Inst)!;
    private static readonly FieldInfo FrequencyTransmitChanged = typeof(vatsys.VSCSFrequency).GetField("TransmitChanged", Inst)!;
    // What Audio.AddVSCSFrequency does: add to its list under its lock (which Audio.VSCSFrequencies takes too), hook the
    // handlers that tell Audio for VATSIM and the network of the frequency's RX and TX, and raise VSCSFrequenciesChanged
    private static readonly FieldInfo AudioFrequencyList = typeof(vatsys.Audio).GetField("vscsFrequencies", Inst)!;
    private static readonly FieldInfo AudioFrequencyListLock = typeof(vatsys.Audio).GetField("vscsLock", Stat)!;
    private static readonly MethodInfo AudioOnReceiveChanged = typeof(vatsys.Audio)
        .GetMethod("Freq_ReceiveChanged", Inst, null, [typeof(object), typeof(EventArgs)], null)!;
    private static readonly MethodInfo AudioOnTransmitChanged = typeof(vatsys.Audio)
        .GetMethod("Freq_TransmitChanged", Inst, null, [typeof(object), typeof(EventArgs)], null)!;
    private static readonly FieldInfo AudioFrequenciesChanged =
        typeof(vatsys.Audio).GetField(nameof(vatsys.Audio.VSCSFrequenciesChanged), Stat)!;
    // AFV.GetVSCSFrequencies(station, searchGroup, firstLoad): the look-up vatSys's add frequency page does first
    private static readonly MethodInfo AfvLookUpFrequencies = typeof(vatsys.AFV)
        .GetMethod("GetVSCSFrequencies", Inst | Stat, null, [typeof(string), typeof(bool), typeof(bool)], null)!;

    /// <summary>Returns null when Guard, Unicom and holding a Tx key can work with this vatSys, otherwise what is missing.</summary>
    public static string? ValidateSpecialFrequencies()
    {
        var missing = new List<string>();
        if (AliasedFrequencyConstructor == null) missing.Add("VSCSFrequency(string, uint, uint)");
        if (FrequencyStationTransceivers?.PropertyType != typeof(List<GeoVR.Shared.StationTransceiverDto>)
            || FrequencyStationTransceivers.GetGetMethod(true) == null
            || FrequencyStationTransceivers.GetSetMethod(true) == null) missing.Add("VSCSFrequency.StationTransceivers");
        if (FrequencyAliasSetter == null) missing.Add("VSCSFrequency.AliasFrequency");
        if (FrequencyTransmitField?.FieldType != typeof(bool)) missing.Add("VSCSFrequency.transmit");
        if (FrequencyTransmitChanged?.FieldType != typeof(EventHandler)) missing.Add("VSCSFrequency.TransmitChanged");
        if (AudioInstance?.FieldType != typeof(vatsys.Audio)) missing.Add("Audio.Instance");
        if (AudioFrequencyList?.FieldType != typeof(List<vatsys.VSCSFrequency>)) missing.Add("Audio.vscsFrequencies");
        if (AudioFrequencyListLock?.FieldType != typeof(object)) missing.Add("Audio.vscsLock");
        if (AudioOnReceiveChanged == null) missing.Add("Audio.Freq_ReceiveChanged");
        if (AudioOnTransmitChanged == null) missing.Add("Audio.Freq_TransmitChanged");
        if (AudioFrequenciesChanged?.FieldType != typeof(EventHandler)) missing.Add("Audio.VSCSFrequenciesChanged");
        if (AfvLookUpFrequencies?.ReturnType != typeof(Task<List<vatsys.VSCSFrequency>>)) missing.Add("AFV.GetVSCSFrequencies");
        if (AfvUpdateFrequencies == null) missing.Add("AFV.UpdateFrequencies");
        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    /// <summary>
    /// A frequency for the VSCS that is not an Audio for VATSIM station, at every transceiver site of
    /// <paramref name="sitesOf"/>, once each.
    /// </summary>
    public static vatsys.VSCSFrequency NewSiteSharingFrequency(
        string name, uint frequency, uint alias, IEnumerable<vatsys.VSCSFrequency> sitesOf)
    {
        var made = (vatsys.VSCSFrequency)AliasedFrequencyConstructor.Invoke([name, frequency, alias]);
        FrequencyStationTransceivers.SetValue(made, SitesOf(sitesOf));
        return made;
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
            return false;

        FrequencyStationTransceivers.SetValue(frequency, sites);
        return true;
    }

    private static List<GeoVR.Shared.StationTransceiverDto> GetSites(vatsys.VSCSFrequency frequency) =>
        FrequencyStationTransceivers.GetValue(frequency) as List<GeoVR.Shared.StationTransceiverDto> ?? [];

    // Copies, so that vatSys never shares one between frequencies
    private static List<GeoVR.Shared.StationTransceiverDto> SitesOf(IEnumerable<vatsys.VSCSFrequency> frequencies)
    {
        var sites = new List<GeoVR.Shared.StationTransceiverDto>();
        var seen = new HashSet<(double, double, double, double)>();
        foreach (var site in frequencies.SelectMany(GetSites))
        {
            if (site == null || !seen.Add(SiteKey(site)))
                continue;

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

    private static (double, double, double, double) SiteKey(GeoVR.Shared.StationTransceiverDto site) => (
        Math.Round(site.LatDeg, 6),
        Math.Round(site.LonDeg, 6),
        Math.Round(site.HeightMslM, 1),
        Math.Round(site.HeightAglM, 1));

    public static void SetAlias(vatsys.VSCSFrequency frequency, uint alias) => FrequencyAliasSetter.Invoke(frequency, [alias]);

    /// <summary>
    /// Has vatSys look up a station's frequencies, with their transceiver sites, as its add frequency page does. vatSys
    /// shows its own error if the station is not found. Needs the network.
    /// </summary>
    public static Task<List<vatsys.VSCSFrequency>> LookUpFrequencies(string station, bool group) =>
        (Task<List<vatsys.VSCSFrequency>>)AfvLookUpFrequencies.Invoke(null, [station, group, false]);

    /// <summary>What <see cref="AddFrequencies"/> did.</summary>
    /// <param name="Added">Those put on the VSCS.</param>
    /// <param name="TooMany">Those left out, as the VSCS already had as many as count.</param>
    /// <param name="Errors">The exceptions of VSCSFrequenciesChanged handlers that failed.</param>
    internal sealed record AddedFrequencies(
        IReadOnlyList<vatsys.VSCSFrequency> Added,
        IReadOnlyList<vatsys.VSCSFrequency> TooMany,
        IReadOnlyList<Exception> Errors);

    /// <summary>
    /// Puts frequencies on the VSCS as vatSys's AddVSCSFrequency does, but with only those that <paramref name="counts"/>
    /// toward its <see cref="MaxFrequencies"/>. A name already on the VSCS is left out, as vatSys leaves it out. Raises
    /// VSCSFrequenciesChanged once, if any was added, calling every handler whatever fails. UI thread only.
    /// </summary>
    public static AddedFrequencies AddFrequencies(
        IEnumerable<vatsys.VSCSFrequency> frequencies,
        Func<vatsys.VSCSFrequency, bool> counts)
    {
        var audio = AudioInstance.GetValue(null) ?? throw new InvalidOperationException("vatSys's audio is not started");
        var onReceiveChanged = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), audio, AudioOnReceiveChanged);
        var onTransmitChanged = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), audio, AudioOnTransmitChanged);

        var added = new List<vatsys.VSCSFrequency>();
        var tooMany = new List<vatsys.VSCSFrequency>();
        lock (AudioFrequencyListLock.GetValue(null))
        {
            var list = (List<vatsys.VSCSFrequency>)AudioFrequencyList.GetValue(audio);
            foreach (var frequency in frequencies)
            {
                if (list.Any(f => f.Name == frequency.Name))
                    continue;

                if (counts(frequency) && list.Count(counts) >= MaxFrequencies)
                {
                    tooMany.Add(frequency);
                    continue;
                }

                list.Add(frequency);
                frequency.ReceiveChanged += onReceiveChanged;
                frequency.TransmitChanged += onTransmitChanged;
                added.Add(frequency);
            }
        }

        var errors = added.Count > 0 ? Raise(AudioFrequenciesChanged.GetValue(null), audio) : [];
        return new AddedFrequencies(added, tooMany, errors);
    }

    /// <summary>
    /// Sets TX on the frequencies as one change: every field first, and only then the events, so that what vatSys does
    /// on each (Audio for VATSIM's transceivers, the network's frequencies) only ever sees the final state. Returns the
    /// exceptions of handlers that failed: every event is raised, whatever fails. UI thread only.
    /// </summary>
    public static IReadOnlyList<Exception> SetTransmit(IReadOnlyCollection<(vatsys.VSCSFrequency Frequency, bool Transmit)> changes)
    {
        var changed = changes.Where(c => c.Frequency.Transmit != c.Transmit).ToList();
        foreach (var (frequency, transmit) in changed)
        {
            FrequencyTransmitField.SetValue(frequency, transmit);
        }

        return changed.SelectMany(c => RaiseTransmitChanged(c.Frequency)).ToList();
    }

    /// <summary>
    /// Raises the frequency's TransmitChanged though TX has not changed, so that vatSys tells Audio for VATSIM and the
    /// network again (after its alias changed). Returns the exceptions of handlers that failed. UI thread only.
    /// </summary>
    public static IReadOnlyList<Exception> RaiseTransmitChanged(vatsys.VSCSFrequency frequency) =>
        Raise(FrequencyTransmitChanged.GetValue(frequency), frequency);

    // Calls every handler, whatever fails, and returns what failed
    private static IReadOnlyList<Exception> Raise(object? handlers, object sender)
    {
        if (handlers is not EventHandler handler)
            return [];

        var errors = new List<Exception>();
        foreach (var each in handler.GetInvocationList().Cast<EventHandler>())
        {
            try
            {
                each(sender, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        }

        return errors;
    }
}
