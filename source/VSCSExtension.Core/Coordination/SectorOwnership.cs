namespace VSCSExtension.Core.Coordination;

/// <summary>A sector of the profile.</summary>
/// <param name="Name">The sector's name (its position ID).</param>
/// <param name="Callsign">The callsign of the sector's own position.</param>
/// <param name="ResponsibleSectors">The names of the sectors it is responsible for when theirs are offline.</param>
public sealed record ProfileSector(string Name, string Callsign, IReadOnlyList<string> ResponsibleSectors);

/// <summary>A controller who is online.</summary>
/// <param name="Callsign">The controller's callsign.</param>
/// <param name="ReportedSectors">The names of the sectors the controller reported owning, or null if they reported none.</param>
public sealed record OnlineController(string Callsign, IReadOnlyList<string>? ReportedSectors);

/// <summary>A sector whose own position is offline, and the online controller who has it.</summary>
/// <param name="Name">The sector's name.</param>
/// <param name="Callsign">The callsign of the sector's own position.</param>
/// <param name="Controller">The callsign of the controller who has the sector.</param>
public sealed record CoveredSector(string Name, string Callsign, string Controller);

/// <summary>
/// Works out which online controller has each sector whose own position is offline.
/// </summary>
public static class SectorOwnership
{
    /// <summary>
    /// The sectors, in the profile's order, that another online controller has while their own position is offline. A
    /// sector goes to the first controller that reported owning it. Otherwise it goes to the controller, among those who
    /// reported nothing, whose own sector is responsible for it with the fewest responsible sectors, as vatSys picks the
    /// next sector for a handoff. A sector whose own position is online, that this controller owns, or that nobody has, is
    /// left out.
    /// </summary>
    /// <param name="sectors">The sectors of the profile.</param>
    /// <param name="controllers">The other controllers who are online.</param>
    /// <param name="ownSectors">The names of the sectors this controller owns.</param>
    public static IReadOnlyList<CoveredSector> FindCovered(
        IReadOnlyList<ProfileSector> sectors,
        IReadOnlyList<OnlineController> controllers,
        IReadOnlyCollection<string> ownSectors)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var online = new HashSet<string>(controllers.Select(c => c.Callsign), comparer);
        var own = new HashSet<string>(ownSectors, comparer);
        var reporters = controllers.Where(c => c.ReportedSectors is { Count: > 0 }).ToList();
        // By callsign, so the controller's own spelling of it is the one given
        var unreported = new Dictionary<string, string>(comparer);
        foreach (var controller in controllers.Where(c => c.ReportedSectors is not { Count: > 0 }))
        {
            unreported[controller.Callsign] = controller.Callsign;
        }

        var covered = new List<CoveredSector>();
        foreach (var sector in sectors)
        {
            if (string.IsNullOrWhiteSpace(sector.Name)
                || string.IsNullOrWhiteSpace(sector.Callsign)
                || online.Contains(sector.Callsign)
                || own.Contains(sector.Name))
            {
                continue;
            }

            var controller = reporters
                .FirstOrDefault(c => c.ReportedSectors!.Contains(sector.Name, comparer))
                ?.Callsign;
            if (controller is null
                && sectors
                    .Where(s => unreported.ContainsKey(s.Callsign) && s.ResponsibleSectors.Contains(sector.Name, comparer))
                    .OrderBy(s => s.ResponsibleSectors.Count)
                    .FirstOrDefault() is { } responsible)
            {
                controller = unreported[responsible.Callsign];
            }

            if (controller is not null)
            {
                covered.Add(new CoveredSector(sector.Name, sector.Callsign, controller));
            }
        }

        return covered;
    }
}
