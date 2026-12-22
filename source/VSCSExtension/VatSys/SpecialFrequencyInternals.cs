using System.Reflection;
using GeoVR.Shared;
using vatsys;

namespace VSCSExtension.VatSys;

/// <summary>
/// The vatSys internals that Guard and Unicom and holding a Tx key need, found by reflection: making a frequency that is
/// not an Audio for VATSIM station, putting frequencies on the VSCS without Guard and Unicom counting toward vatSys's 8,
/// and switching TX in one change. None of it is in vatSys's plugin API.
/// </summary>
static class SpecialFrequencyInternals
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    /// <summary>
    /// The most frequencies vatSys takes (Audio.MAX_FREQ_COUNT): its AddVSCSFrequency refuses more. <see cref="Add"/>
    /// counts only the controller's own.
    /// </summary>
    public const int MaxFrequencies = 8;

    /// <summary>vatSys's "no frequency" (VSCSFrequency.None), which as an alias means none.</summary>
    public const uint NoFrequency = 199_998_000;

    // new VSCSFrequency(name, frequency, alias), as vatSys makes an Audio for VATSIM station's in AFV.GetFrequencies
    static readonly ConstructorInfo? FrequencyConstructor = typeof(VSCSFrequency).GetConstructor(
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
        null,
        [typeof(string), typeof(uint), typeof(uint)],
        null);

    // The transceiver sites vatSys makes the frequency's transceivers at, in AFV.UpdateTransceivers
    static readonly PropertyInfo? StationTransceivers = typeof(VSCSFrequency).GetProperty("StationTransceivers", Any);

    // The frequency vatSys reports to the network for it, and sends its text on (GetFSDFrequency)
    static readonly MethodInfo? AliasSetter =
        typeof(VSCSFrequency).GetProperty(nameof(VSCSFrequency.AliasFrequency), Any)?.GetSetMethod(true);

    // Transmit's own field, and the delegate of its TransmitChanged event: the setter is no more than the two
    static readonly FieldInfo? TransmitField = typeof(VSCSFrequency).GetField("transmit", Any);
    static readonly FieldInfo? TransmitChangedField = typeof(VSCSFrequency).GetField("TransmitChanged", Any);

    // What vatSys's Audio.AddVSCSFrequency does, done here so that Guard and Unicom do not count toward its 8: add to its
    // list under its lock, hook the handlers that tell Audio for VATSIM and the network of the frequency's RX and TX, and
    // raise VSCSFrequenciesChanged. Audio.VSCSFrequencies takes the same lock, so no one sees a half-made list.
    static readonly FieldInfo? AudioInstance = typeof(Audio).GetField("Instance", Any);
    static readonly FieldInfo? FrequencyList = typeof(Audio).GetField("vscsFrequencies", Any);
    static readonly FieldInfo? FrequencyListLock = typeof(Audio).GetField("vscsLock", Any);
    static readonly MethodInfo? OnReceiveChanged = typeof(Audio).GetMethod(
        "Freq_ReceiveChanged", Any, null, [typeof(object), typeof(EventArgs)], null);
    static readonly MethodInfo? OnTransmitChanged = typeof(Audio).GetMethod(
        "Freq_TransmitChanged", Any, null, [typeof(object), typeof(EventArgs)], null);
    static readonly FieldInfo? FrequenciesChangedField = typeof(Audio).GetField(nameof(Audio.VSCSFrequenciesChanged), Any);

    // AFV.GetVSCSFrequencies(station, searchGroup, firstLoad): vatSys's look-up of a station's frequencies (and, with
    // searchGroup, its group's), as its add frequency page does before AddVSCSFrequency
    static readonly MethodInfo? LookUpFrequencies = typeof(AFV).GetMethod(
        "GetVSCSFrequencies", Any, null, [typeof(string), typeof(bool), typeof(bool)], null);

    // Has vatSys send Audio for VATSIM its transceivers again
    static readonly MethodInfo? AfvUpdateFrequencies =
        typeof(AFV).GetMethod("UpdateFrequencies", Any, null, Type.EmptyTypes, null);

    /// <summary>Null if this vatSys has all of it, else what is missing.</summary>
    public static string? Missing()
    {
        var missing = new List<string>();

        void Check(bool present, string name)
        {
            if (!present) missing.Add(name);
        }

        Check(FrequencyConstructor is not null, "VSCSFrequency(string, uint, uint)");
        Check(StationTransceivers?.PropertyType == typeof(List<StationTransceiverDto>)
              && StationTransceivers.GetGetMethod(true) is not null
              && StationTransceivers.GetSetMethod(true) is not null, "VSCSFrequency.StationTransceivers");
        Check(AliasSetter is not null, "VSCSFrequency.AliasFrequency");
        Check(TransmitField?.FieldType == typeof(bool), "VSCSFrequency.transmit");
        Check(TransmitChangedField?.FieldType == typeof(EventHandler), "VSCSFrequency.TransmitChanged");
        Check(AudioInstance?.FieldType == typeof(Audio), "Audio.Instance");
        Check(FrequencyList?.FieldType == typeof(List<VSCSFrequency>), "Audio.vscsFrequencies");
        Check(FrequencyListLock is { IsStatic: true, FieldType: var lockType } && lockType == typeof(object), "Audio.vscsLock");
        Check(OnReceiveChanged is { IsStatic: false }, "Audio.Freq_ReceiveChanged");
        Check(OnTransmitChanged is { IsStatic: false }, "Audio.Freq_TransmitChanged");
        Check(FrequenciesChangedField is { IsStatic: true, FieldType: var changedType } && changedType == typeof(EventHandler),
            "Audio.VSCSFrequenciesChanged");
        Check(LookUpFrequencies?.ReturnType == typeof(Task<List<VSCSFrequency>>), "AFV.GetVSCSFrequencies");
        Check(AfvUpdateFrequencies is not null, "AFV.UpdateFrequencies");
        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    /// <summary>A frequency for the VSCS that is not an Audio for VATSIM station, with no transceivers yet.</summary>
    public static VSCSFrequency NewFrequency(string name, uint frequency, uint alias) =>
        (VSCSFrequency)FrequencyConstructor!.Invoke([name, frequency, alias]);

    public static IReadOnlyList<StationTransceiverDto> GetSites(VSCSFrequency frequency) =>
        StationTransceivers!.GetValue(frequency) as List<StationTransceiverDto> ?? [];

    public static void SetSites(VSCSFrequency frequency, IEnumerable<StationTransceiverDto> sites) =>
        StationTransceivers!.SetValue(frequency, sites.ToList());

    public static void SetAlias(VSCSFrequency frequency, uint alias) => AliasSetter!.Invoke(frequency, [alias]);

    /// <summary>
    /// Has vatSys look up a station's frequencies, with their transceiver sites, as its add frequency page does. vatSys
    /// shows its own error if the station is not found. Needs the network.
    /// </summary>
    public static Task<List<VSCSFrequency>> LookUp(string station, bool group) =>
        (Task<List<VSCSFrequency>>)LookUpFrequencies!.Invoke(null, [station, group, false]);

    /// <summary>
    /// Puts frequencies on the VSCS as vatSys's AddVSCSFrequency does, but with only those that <paramref name="counts"/>
    /// toward vatSys's <see cref="MaxFrequencies"/>. A name already on the VSCS is left out, as vatSys leaves it out.
    /// Raises VSCSFrequenciesChanged once, if any was added. The caller checks that each has transceiver sites.
    /// </summary>
    /// <returns>
    /// Those added, those left out because the VSCS already had as many as count, and the exceptions of
    /// VSCSFrequenciesChanged handlers that failed (all of them are called, whatever fails).
    /// </returns>
    public static (IReadOnlyList<VSCSFrequency> Added, IReadOnlyList<VSCSFrequency> TooMany, IReadOnlyList<Exception> Errors) Add(
        IEnumerable<VSCSFrequency> frequencies,
        Func<VSCSFrequency, bool> counts)
    {
        var audio = (Audio?)AudioInstance!.GetValue(null) ?? throw new InvalidOperationException("vatSys's audio is not started");
        var onReceiveChanged = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), audio, OnReceiveChanged!);
        var onTransmitChanged = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), audio, OnTransmitChanged!);

        var added = new List<VSCSFrequency>();
        var tooMany = new List<VSCSFrequency>();
        var errors = new List<Exception>();
        lock (FrequencyListLock!.GetValue(null))
        {
            var list = (List<VSCSFrequency>)FrequencyList!.GetValue(audio);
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

        if (added.Count > 0 && FrequenciesChangedField!.GetValue(null) is EventHandler handlers)
        {
            // As vatSys raises it, from Audio
            foreach (var handler in handlers.GetInvocationList().Cast<EventHandler>())
            {
                try
                {
                    handler(audio, EventArgs.Empty);
                }
                catch (Exception ex)
                {
                    errors.Add(ex);
                }
            }
        }

        return (added, tooMany, errors);
    }

    /// <summary>
    /// Sets TX on the frequencies as one change: every field first, and only then the events, so that what vatSys
    /// does on each (Audio for VATSIM's transceivers, the network's frequencies) only ever sees the final state.
    /// </summary>
    /// <returns>The exceptions of handlers that failed. All the events are raised, whatever fails.</returns>
    public static IReadOnlyList<Exception> SetTransmit(IReadOnlyCollection<(VSCSFrequency Frequency, bool Transmit)> changes)
    {
        var changed = changes.Where(c => c.Frequency.Transmit != c.Transmit).ToList();
        foreach (var (frequency, transmit) in changed)
        {
            TransmitField!.SetValue(frequency, transmit);
        }

        var errors = new List<Exception>();
        foreach (var (frequency, _) in changed)
        {
            errors.AddRange(RaiseTransmitChanged(frequency));
        }

        return errors;
    }

    /// <summary>
    /// Raises the frequency's TransmitChanged though TX has not changed, so that vatSys tells Audio for VATSIM and the
    /// network again (after its alias changed).
    /// </summary>
    /// <returns>The exceptions of handlers that failed. All of them are called, whatever fails.</returns>
    public static IReadOnlyList<Exception> RaiseTransmitChanged(VSCSFrequency frequency)
    {
        var errors = new List<Exception>();
        if (TransmitChangedField!.GetValue(frequency) is not EventHandler handlers)
            return errors;

        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler>())
        {
            try
            {
                handler(frequency, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        }

        return errors;
    }

    /// <summary>Has vatSys send Audio for VATSIM its transceivers again.</summary>
    public static void UpdateFrequencies() => AfvUpdateFrequencies!.Invoke(null, null);
}
