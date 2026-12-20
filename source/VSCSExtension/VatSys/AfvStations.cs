using System.Collections.Concurrent;
using System.Reflection;
using vatsys;

namespace VSCSExtension.VatSys;

/// <summary>
/// Reads Audio for Voice's stations through vatSys's own AFV client: the stations in range of the controller, and each
/// one's frequency. vatSys's add frequency page looks stations up the same way (AFV.GetFrequencies). These are reads
/// from the AFV API with vatSys's own session; nothing is sent to the VATSIM network.
/// </summary>
/// <remarks>
/// vatSys keeps its AFV client private, so this reaches it by reflection: the AFV singleton (AFV.instance), its client
/// (AFV.Client, a GeoVR NAudioUserClient), and the client's ApiServerConnection, whose methods are public.
/// </remarks>
static class AfvStations
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const int ParallelLookups = 8;

    // Station frequencies do not change while vatSys runs, so each is looked up once
    static readonly ConcurrentDictionary<string, uint?> Frequencies = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// vatSys's connection to the AFV API, or null if AFV is not connected (or this vatSys keeps it elsewhere). Call
    /// on vatSys's UI thread.
    /// </summary>
    public static object? GetApi()
    {
        var instance = typeof(AFV).GetField("instance", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
        var client = instance?.GetType().GetField("Client", Private)?.GetValue(instance);
        if (client is null || client.GetType().GetProperty("IsConnected")?.GetValue(client) is not true)
            return null;

        return client.GetType().GetProperty("ApiServerConnection")?.GetValue(client);
    }

    /// <summary>The names of the stations in range of the callsign, as AFV gives them.</summary>
    public static async Task<IReadOnlyList<string>> InRange(object api, string callsign)
    {
        var method = api.GetType().GetMethod("GetStationsInRange", [typeof(string)]);
        if (method?.Invoke(api, [callsign]) is not Task<IEnumerable<string>> task)
            return [];

        return (await task.ConfigureAwait(false))?.Where(n => !string.IsNullOrWhiteSpace(n)).ToList() ?? [];
    }

    /// <summary>The stations' frequencies in Hz, looked up a few at a time. A station AFV has no frequency for is null.</summary>
    public static async Task<IReadOnlyDictionary<string, uint?>> FrequenciesOf(
        object api,
        IEnumerable<string> stations,
        CancellationToken cancellationToken)
    {
        using var gate = new SemaphoreSlim(ParallelLookups);
        var names = stations.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var frequencies = await Task.WhenAll(names.Select(async name =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await FrequencyOf(api, name).ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        })).ConfigureAwait(false);

        var result = new Dictionary<string, uint?>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < names.Count; i++)
        {
            result[names[i]] = frequencies[i];
        }

        return result;
    }

    static async Task<uint?> FrequencyOf(object api, string station)
    {
        if (Frequencies.TryGetValue(station, out var known))
            return known;

        try
        {
            var method = api.GetType().GetMethod("GetStation", [typeof(string)]);
            if (method?.Invoke(api, [station]) is not Task task)
                return null;

            await task.ConfigureAwait(false);
            var dto = task.GetType().GetProperty("Result")?.GetValue(task);
            var frequency = dto?.GetType().GetProperty("Frequency")?.GetValue(dto) as uint?;
            Frequencies[station] = frequency;
            return frequency;
        }
        catch (Exception)
        {
            // Not found, or AFV did not answer. Not remembered, so it is tried again next time.
            return null;
        }
    }
}
