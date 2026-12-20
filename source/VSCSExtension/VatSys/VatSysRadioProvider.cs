using Microsoft.Extensions.Logging;
using vatsys;
using VSCSExtension.Core.Radio;

namespace VSCSExtension.VatSys;

/// <summary>
/// vatSys's VSCS frequencies, through vatSys's public plugin API.
/// </summary>
sealed class VatSysRadioProvider(ILogger<VatSysRadioProvider> logger) : IRadioProvider, IDisposable
{
    readonly object _gate = new();

    // Only changed on vatSys's UI thread. _snapshot and _transmitting are read from any thread, under _gate.
    Dictionary<string, VSCSFrequency> _frequenciesById = new();
    IReadOnlyList<RadioStation> _snapshot = [];
    bool _transmitting;
    bool _started;

    public event EventHandler? StationsChanged;

    public event EventHandler? TransmittingChanged;

    public bool Transmitting
    {
        get
        {
            lock (_gate)
            {
                return _transmitting;
            }
        }
    }

    /// <summary>Starts following vatSys's frequencies. Call on vatSys's UI thread.</summary>
    public void Start()
    {
        if (_started)
            return;
        
        _started = true;
        Audio.VSCSFrequenciesChanged += OnFrequenciesChanged;
        Audio.TransmittingChanged += OnTransmittingChanged;
        
        Refresh();
        OnTransmittingChanged(null, EventArgs.Empty);
    }

    public IReadOnlyList<RadioStation> GetStations()
    {
        lock (_gate)
        {
            return _snapshot;
        }
    }

    // A frequency that transmits must also receive: TX turns RX on, and RX off turns TX off. RX can be on alone.

    public Task SetReceive(string stationId, bool receive, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            var frequency = GetFrequency(stationId);
            if (!receive && frequency.Transmit)
            {
                frequency.Transmit = false;
            }

            frequency.Receive = receive;
        });
    }

    public Task SetTransmit(string stationId, bool transmit, CancellationToken cancellationToken)
    {
        return VatSysThread.Run(() =>
        {
            var frequency = GetFrequency(stationId);
            if (transmit && !frequency.Receive)
            {
                frequency.Receive = true;
            }

            frequency.Transmit = transmit;
        });
    }

    VSCSFrequency GetFrequency(string stationId)
    {
        return _frequenciesById.TryGetValue(stationId, out var frequency)
            ? frequency
            : throw new KeyNotFoundException($"vatSys has no frequency {stationId}");
    }

    void OnFrequenciesChanged(object? sender, EventArgs e) => Refresh();

    void OnFrequencyChanged(object? sender, EventArgs e) => Refresh();

    void OnTransmittingChanged(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            _transmitting = Audio.Transmitting;
        }

        TransmittingChanged?.Invoke(this, EventArgs.Empty);
    }

    // Runs on vatSys's UI thread: vatSys raises its events there.
    void Refresh()
    {
        try
        {
            foreach (var frequency in _frequenciesById.Values)
            {
                Unsubscribe(frequency);
            }

            var frequenciesById = new Dictionary<string, VSCSFrequency>(StringComparer.Ordinal);
            var snapshot = new List<RadioStation>();
            foreach (var frequency in Audio.VSCSFrequencies.ToArray())
            {
                if (frequency is null)
                    continue;

                var id = $"{frequency.Frequency}:{frequency.Name}";
                if (frequenciesById.ContainsKey(id))
                    continue;

                frequenciesById.Add(id, frequency);
                Subscribe(frequency);
                snapshot.Add(new RadioStation(
                    id,
                    frequency.Name ?? string.Empty,
                    frequency.Frequency,
                    frequency.Receive,
                    frequency.Transmit,
                    frequency.Receiving,
                    frequency.ReceivingCallsigns?.ToArray() ?? []));
            }

            _frequenciesById = frequenciesById;
            lock (_gate)
            {
                _snapshot = snapshot;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cannot read the vatSys frequencies");
            return;
        }

        StationsChanged?.Invoke(this, EventArgs.Empty);
    }

    void Subscribe(VSCSFrequency frequency)
    {
        frequency.ReceiveChanged += OnFrequencyChanged;
        frequency.TransmitChanged += OnFrequencyChanged;
        frequency.ReceivingChanged += OnFrequencyChanged;
    }

    void Unsubscribe(VSCSFrequency frequency)
    {
        frequency.ReceiveChanged -= OnFrequencyChanged;
        frequency.TransmitChanged -= OnFrequencyChanged;
        frequency.ReceivingChanged -= OnFrequencyChanged;
    }

    /// <summary>Stops following vatSys's frequencies. Call on vatSys's UI thread.</summary>
    public void Stop()
    {
        if (!_started)
            return;
        
        _started = false;

        Audio.VSCSFrequenciesChanged -= OnFrequenciesChanged;
        Audio.TransmittingChanged -= OnTransmittingChanged;
        
        foreach (var frequency in _frequenciesById.Values)
        {
            Unsubscribe(frequency);
        }
        
        _frequenciesById.Clear();
    }

    // StopAsync normally stops the provider first, on the UI thread
    public void Dispose()
    {
        VatSysThread.Run(Stop);
    }
}
