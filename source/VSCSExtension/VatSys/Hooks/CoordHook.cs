using System.Threading;
using System;
using Microsoft.Extensions.Logging;
using NAudio.Wave.SampleProviders;
using VSCSExtension.Core.Playback.Audio;

namespace VSCSExtension.VatSys.Hooks;

/// <summary>
/// Listens to the hotline/coldline audio vatSys receives (only lines you have open: vatSys
/// mutes everyone else) and puts the coord replay player into vatSys's coord mixer, so a coord
/// replay comes out wherever coord audio normally goes, at the vatSys coord volume.
/// Read-only towards vatSys: it adds one event handler and one mixer input, both removed on Unhook.
/// </summary>
internal sealed class CoordHook : IDisposable
{
    private readonly Func<object?> getMumble;
    private readonly CoordRecorder recorder;
    private readonly ReplayPlayer player;
    private readonly ClipStore store;
    private readonly ILogger logger;
    private readonly Action? onTick;
    private readonly object sync = new object();
    private Timer? timer;
    private object? protocol;
    private Delegate? subscription;
    private MixingSampleProvider? mixer;

    public CoordHook(Func<object?> getMumble, CoordRecorder recorder, ReplayPlayer player, ClipStore store, ILogger logger, Action? onTick = null)
    {
        this.onTick = onTick;
        this.store = store;
        this.logger = logger;
        this.getMumble = getMumble;
        this.recorder = recorder;
        this.player = player;
    }

    public bool IsHooked { get { lock (sync) return subscription != null; } }

    public void Start(TimeSpan interval)
    {
        timer = new Timer(_ => { try { Tick(); } catch (Exception ex) { logger.LogWarning("coord tick failed: {Error}", ex.GetType().Name); } },
                          null, TimeSpan.Zero, interval);
    }

    /// <summary>
    /// Hooks vatSys's current coord connection, and moves the hook whenever vatSys replaces it
    /// (a reconnect, e.g. by the MumbleReconnect plugin, builds a new protocol and mixer: staying on
    /// the old ones would hear nothing from other controllers and play coord replays nowhere).
    /// </summary>
    public void Tick()
    {
        lock (sync)
        {
            var mumble = getMumble();
            var p = mumble == null ? null : VatSysBridge.GetMumbleProtocol(mumble);
            var m = mumble == null ? null : VatSysBridge.GetMumbleMixer(mumble);

            if (!ReferenceEquals(p, protocol))
            {
                if (subscription != null) { try { VatSysBridge.UnsubscribeCoordAudio(protocol!, subscription); } catch { } }
                subscription = null;
                protocol = p;
                if (p != null)
                {
                    subscription = VatSysBridge.SubscribeCoordAudio(p, OnAudio, logger);
                    logger.LogInformation("hooked coord audio");
                }
            }
            if (!ReferenceEquals(m, mixer))
            {
                try { mixer?.RemoveMixerInput(player); } catch { }
                mixer = m;
                m?.AddMixerInput(player);
            }
        }
        recorder.Tick();
        onTick?.Invoke();
        store.Prune(DateTime.UtcNow);
    }

    private void OnAudio(MumbleSharp.Model.User user, byte[] audio)
    {
        if (user == null || audio == null) return;
        recorder.Feed(user.Name, audio, audio.Length);
    }

    public void Unhook()
    {
        lock (sync)
        {
            if (subscription != null) { try { VatSysBridge.UnsubscribeCoordAudio(protocol!, subscription); } catch { } }
            try { mixer?.RemoveMixerInput(player); } catch { }
            subscription = null;
            protocol = null;
            mixer = null;
        }
        recorder.Reset();
    }

    public void Dispose()
    {
        timer?.Dispose();
        Unhook();
    }
}
