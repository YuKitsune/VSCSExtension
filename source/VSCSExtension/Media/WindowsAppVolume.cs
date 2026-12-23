using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System;
using Microsoft.Extensions.Logging;
using VSCSExtension.Core.Audio;

namespace VSCSExtension.Media;

/// <summary>One of an app's audio sessions (a slider's worth of it in the Windows volume mixer).</summary>
interface IAppSession : IDisposable
{
    /// <summary>
    /// The app and playback device, the same for every stream the app opens there. Windows remembers the
    /// volume by this, so a stream the app reopens starts at whatever level the last one was left at.
    /// </summary>
    string Key { get; }

    bool TryGetVolume(out float level);

    bool SetVolume(float level);
}

/// <summary>
/// Discord's volume in the Windows volume mixer: every audio session of Discord (stable, PTB, Canary) or a third-party client (Vesktop, Legcord, WebCord) on
/// every playback device. Uses Windows' Core Audio directly and releases every Windows audio object as soon
/// as it's done with it (NAudio's wrappers left them for the garbage collector, which piled up hundreds of
/// open audio objects at a time). Nothing is held between calls.
/// <para>
/// The level to come back to is kept per app and device (<see cref="IAppSession.Key"/>), not per stream.
/// Discord closes and reopens its audio (its audio process restarts, a call starts or ends), and Windows
/// starts the new stream at the lowered level. Kept per stream, the new one was either never put back, or
/// was taken as "the level before" and lowered again on top (20% of 20%...), which left Discord stuck near 0.
/// </para>
/// </summary>
sealed class WindowsAppVolume : IAppVolume
{
    /// <summary>The Discord app (stable, PTB, Canary, Development) and third-party clients (Vesktop, Legcord / ArmCord, WebCord).</summary>
    static readonly string[] DiscordNames =
        { "Discord", "DiscordPTB", "DiscordCanary", "DiscordDevelopment", "Vesktop", "Legcord", "ArmCord", "WebCord" };

    /// <summary>How close a level must be to the one the extension set to count as still the extension's.</summary>
    const float Same = 0.002f;

    sealed class Lowered
    {
        public float Original; // the level to come back to
        public float SetTo;    // the level the extension left it at
    }

    readonly string[] names;
    readonly Func<List<IAppSession>> source;
    readonly ILogger logger;

    /// <summary>
    /// By <see cref="IAppSession.Key"/>: what each app/device was lowered from and to. While not ducked, what's
    /// left here is audio that wasn't there to put back: it is put back when it reappears still at the lowered level.
    /// </summary>
    readonly Dictionary<string, Lowered> lowered = new Dictionary<string, Lowered>();
    bool ducking;

    /// <summary>Which process ids are Discord, so each process is looked up once.</summary>
    readonly Dictionary<uint, bool> isDiscord = new Dictionary<uint, bool>();

    /// <param name="processNames">For tests: the apps to lower instead of Discord.</param>
    public WindowsAppVolume(ILogger logger, params string[] processNames)
    {
        this.logger = logger;
        names = processNames.Length > 0 ? processNames : DiscordNames;
        source = DiscordSessions;
    }

    /// <summary>For tests: sessions from somewhere other than Windows.</summary>
    internal WindowsAppVolume(Func<List<IAppSession>> sessions, ILogger logger)
    {
        this.logger = logger;
        names = DiscordNames;
        source = sessions;
    }

    /// <summary>For the leak check and tests: Discord apps/devices lowered right now.</summary>
    internal int Held => ducking ? lowered.Count : 0;

    /// <summary>For tests: Discord audio lowered but not yet put back while not ducked.</summary>
    internal int Pending => ducking ? 0 : lowered.Count;

    /// <summary>For tests: the volume of each matching session right now, read afresh.</summary>
    internal List<float> ReadVolumes()
    {
        var v = new List<float>();
        var sessions = source();
        try
        {
            foreach (var s in sessions)
            {
                if (s.TryGetVolume(out float level))
                {
                    v.Add(level);
                }
            }
        }
        finally { DisposeAll(sessions); }
        return v;
    }

    public int Duck(float level)
    {
        level = Math.Max(0f, Math.Min(1f, level));
        var sessions = source();
        try
        {
            // First every app/device's level to come back to, from its first session seen, then lower them all.
            var decided = new HashSet<string>();
            foreach (var s in sessions)
            {
                if (decided.Contains(s.Key) || !s.TryGetVolume(out float now))
                {
                    continue;
                }

                decided.Add(s.Key);
                if (!lowered.TryGetValue(s.Key, out var l))
                {
                    lowered[s.Key] = new Lowered { Original = now, SetTo = now };
                }
                else if (Math.Abs(now - l.SetTo) > Same)
                {
                    l.Original = now; // moved since the extension lowered it: that's the level to come back to now
                }
                // else: still (or again, for a reopened stream) at the extension's level: the original stands
            }
            int n = 0;
            foreach (var s in sessions)
            {
                if (!decided.Contains(s.Key))
                {
                    continue;
                }

                var l = lowered[s.Key];
                float target = l.Original * level;
                if (s.SetVolume(target))
                {
                    n++;
                }
                else
                {
                    logger.LogWarning("Duck Discord: volume change refused");
                }

                l.SetTo = target;
            }
            ducking = true;
            return n;
        }
        finally { DisposeAll(sessions); }
    }

    public void Restore()
    {
        ducking = false;
        isDiscord.Clear(); // process ids get reused
        if (lowered.Count == 0)
        {
            return;
        }

        PutBack(source());
        if (lowered.Count > 0)
        {
            logger.LogInformation("Duck Discord: {Count} Discord audio not open to put back; will put it back when it reopens", lowered.Count);
        }
    }

    public DiscordState Probe()
    {
        var sessions = source();
        int count = sessions.Count;
        if (!ducking && lowered.Count > 0)
        {
            int before = lowered.Count;
            PutBack(sessions); // disposes them
            if (lowered.Count < before)
            {
                logger.LogInformation("Duck Discord: put back Discord audio that reopened after the duck");
            }
        }
        else
        {
            DisposeAll(sessions);
        }

        if (count > 0)
        {
            return DiscordState.Ready;
        }

        foreach (var n in names)
        {
            var running = Process.GetProcessesByName(n);
            bool any = running.Length > 0;
            foreach (var p in running)
            {
                p.Dispose();
            }

            if (any)
            {
                return DiscordState.NoAudio;
            }
        }
        return DiscordState.NotRunning;
    }

    /// <summary>
    /// Puts each lowered app/device found back to its level from before, and forgets it. One that has been
    /// moved since is left where it is. One not found stays remembered for later.
    /// </summary>
    void PutBack(List<IAppSession> sessions)
    {
        try
        {
            var done = new HashSet<string>();
            foreach (var s in sessions)
            {
                if (!lowered.TryGetValue(s.Key, out var l) || !s.TryGetVolume(out float now))
                {
                    continue;
                }

                if (Math.Abs(now - l.SetTo) > Same) { done.Add(s.Key); continue; } // moved by someone else since
                if (s.SetVolume(l.Original))
                {
                    done.Add(s.Key);
                }
            }
            foreach (var k in done)
            {
                lowered.Remove(k);
            }
        }
        finally { DisposeAll(sessions); }
    }

    static void DisposeAll(List<IAppSession> sessions)
    {
        foreach (var s in sessions)
        {
            s.Dispose();
        }
    }

    sealed class CoreAudioSession : IAppSession
    {
        CoreAudio.ISimpleAudioVolume? control;

        public CoreAudioSession(string key, CoreAudio.ISimpleAudioVolume control)
        {
            Key = key;
            this.control = control;
        }

        public string Key { get; }

        public bool TryGetVolume(out float level)
        {
            level = 0;
            return control != null && control.GetMasterVolume(out level) == 0;
        }

        public bool SetVolume(float level)
        {
            if (control == null)
            {
                return false;
            }

            var ctx = Guid.Empty;
            try { return control.SetMasterVolume(level, ref ctx) == 0; }
            catch { return false; }
        }

        public void Dispose()
        {
            Release(control);
            control = null;
        }
    }

    /// <summary>Discord's sessions on every active playback device. Everything else found is released straight away.</summary>
    List<IAppSession> DiscordSessions()
    {
        var found = new List<IAppSession>();
        CoreAudio.IMMDeviceEnumerator? enumerator = null;
        CoreAudio.IMMDeviceCollection? devices = null;
        try
        {
            enumerator = CoreAudio.CreateEnumerator();
            Check(enumerator.EnumAudioEndpoints(CoreAudio.Render, CoreAudio.DeviceStateActive, out IntPtr devicesPtr));
            devices = CoreAudio.Own<CoreAudio.IMMDeviceCollection>(devicesPtr) ?? throw new COMException("No audio devices");
            Check(devices.GetCount(out uint count));
            for (uint d = 0; d < count; d++)
            {
                CoreAudio.IMMDevice? device = null;
                CoreAudio.IAudioSessionManager2? manager = null;
                CoreAudio.IAudioSessionEnumerator? sessions = null;
                try
                {
                    if (devices.Item(d, out IntPtr devicePtr) != 0)
                    {
                        continue;
                    }

                    device = CoreAudio.Own<CoreAudio.IMMDevice>(devicePtr);
                    if (device == null)
                    {
                        continue;
                    }

                    var iid = typeof(CoreAudio.IAudioSessionManager2).GUID;
                    if (device.Activate(ref iid, CoreAudio.ClsCtxAll, IntPtr.Zero, out IntPtr managerPtr) != 0)
                    {
                        continue;
                    }

                    manager = CoreAudio.Own<CoreAudio.IAudioSessionManager2>(managerPtr);
                    if (manager == null || manager.GetSessionEnumerator(out IntPtr sessionsPtr) != 0)
                    {
                        continue;
                    }

                    sessions = CoreAudio.Own<CoreAudio.IAudioSessionEnumerator>(sessionsPtr);
                    if (sessions == null)
                    {
                        continue;
                    }

                    if (sessions.GetCount(out int n) != 0)
                    {
                        continue;
                    }

                    for (int i = 0; i < n; i++)
                    {
                        CoreAudio.IAudioSessionControl2? session = null;
                        try
                        {
                            if (sessions.GetSession(i, out IntPtr sessionPtr) != 0)
                            {
                                continue;
                            }

                            session = CoreAudio.Own<CoreAudio.IAudioSessionControl2>(sessionPtr);
                            if (session == null)
                            {
                                continue;
                            }

                            if (session.GetProcessId(out uint pid) != 0 || pid == 0 || !IsDiscord(pid))
                            {
                                continue;
                            }
                            // The session identifier (unlike the instance identifier) has no process id in it.
                            if (session.GetSessionIdentifier(out string key) != 0 || key == null)
                            {
                                continue;
                            }

                            found.Add(new CoreAudioSession(key, (CoreAudio.ISimpleAudioVolume)session)); // the same object's volume interface
                            session = null; // kept: handed over above
                        }
                        finally { Release(session); }
                    }
                }
                finally
                {
                    Release(sessions);
                    Release(manager);
                    Release(device);
                }
            }
        }
        catch
        {
            DisposeAll(found);
            throw;
        }
        finally
        {
            Release(devices);
            Release(enumerator);
        }
        return found;
    }

    bool IsDiscord(uint pid)
    {
        if (isDiscord.TryGetValue(pid, out bool yes))
        {
            return yes;
        }

        yes = false;
        try
        {
            using (var p = Process.GetProcessById((int)pid))
            {
                foreach (var n in names)
                {
                    if (string.Equals(p.ProcessName, n, StringComparison.OrdinalIgnoreCase)) { yes = true; break; }
                }
            }
        }
        catch { } // exited, or not ours to see
        return isDiscord[pid] = yes;
    }

    static void Check(int hr) { if (hr != 0)
        {
            Marshal.ThrowExceptionForHR(hr);
        }
    }

    /// <summary>Every wrapper here is the extension's own (see <see cref="CoreAudio.Own{T}"/>), so releasing it never touches vatSys's.</summary>
    static void Release(object? com)
    {
        if (com != null && Marshal.IsComObject(com))
        {
            try { Marshal.FinalReleaseComObject(com); } catch { }
        }
    }
}

/// <summary>The few Windows Core Audio interfaces Duck Discord needs (method order must match Windows').</summary>
static class CoreAudio
{
    public const int Render = 0;
    public const uint DeviceStateActive = 1;
    public const uint ClsCtxAll = 0x17;

    static Guid EnumeratorClsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");

    [DllImport("ole32.dll")]
static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint clsCtx, ref Guid iid, out IntPtr instance);

    /// <summary>
    /// Windows hands every caller in a process the same device enumerator (and often the same devices), and
    /// vatSys's NAudio already holds them. .NET normally reuses the wrapper it made for vatSys, typed as NAudio's
    /// own class, so the extension's cast failed on every check, and releasing that shared wrapper would break
    /// vatSys's. So every Windows audio object here gets a wrapper of the extension's own instead.
    /// </summary>
    public static IMMDeviceEnumerator CreateEnumerator()
    {
        var iid = typeof(IMMDeviceEnumerator).GUID;
        int hr = CoCreateInstance(ref EnumeratorClsid, IntPtr.Zero, 1 /* in-process */, ref iid, out IntPtr p);
        if (hr != 0)
        {
            Marshal.ThrowExceptionForHR(hr);
        }

        return Own<IMMDeviceEnumerator>(p) ?? throw new COMException("No audio device enumerator");
    }

    /// <summary>Wraps a Windows object the extension was just given in a wrapper of its own (never one vatSys holds), and drops the raw reference.</summary>
    public static T? Own<T>(IntPtr p) where T : class
    {
        if (p == IntPtr.Zero)
        {
            return null;
        }

        object o;
        try { o = Marshal.GetUniqueObjectForIUnknown(p); }
        finally { Marshal.Release(p); }
        if (o is T t)
        {
            return t;
        }

        Marshal.FinalReleaseComObject(o);
        throw new InvalidCastException("Windows audio object has no " + typeof(T).Name);
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IntPtr devices);
        // (later methods not used)
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IntPtr device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, out IntPtr instance);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionManager2
    {
        // IAudioSessionManager
        [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, uint flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, uint flags, out IntPtr volume);
        // IAudioSessionManager2
        [PreserveSig] int GetSessionEnumerator(out IntPtr sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, out IntPtr session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionControl2
    {
        // IAudioSessionControl
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr context);
        [PreserveSig] int GetGroupingParam(out Guid grouping);
        [PreserveSig] int SetGroupingParam(IntPtr grouping, IntPtr context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr events);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr events);
        // IAudioSessionControl2
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint pid);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid eventContext);
        [PreserveSig] int GetMasterVolume(out float level);
    }
}
