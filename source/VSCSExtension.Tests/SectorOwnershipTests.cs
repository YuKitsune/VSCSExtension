using Shouldly;
using VSCSExtension.Core.Coordination;

namespace VSCSExtension.Tests;

public class SectorOwnershipTests
{
    // A small profile: ASP is responsible for ARL, ELW and HUO, and BIK for ARL and ELW
    static readonly ProfileSector Arl = new("ARL", "ML-ARL_CTR", []);
    static readonly ProfileSector Elw = new("ELW", "ML-ELW_CTR", []);
    static readonly ProfileSector Huo = new("HUO", "ML-HUO_CTR", []);
    static readonly ProfileSector Bik = new("BIK", "ML-BIK_CTR", ["ARL", "ELW"]);
    static readonly ProfileSector Asp = new("ASP", "ML-ASP_CTR", ["ARL", "ELW", "HUO", "BIK"]);
    static readonly ProfileSector[] Profile = [Arl, Elw, Huo, Bik, Asp];

    static IReadOnlyList<CoveredSector> Find(
        IReadOnlyList<OnlineController> controllers,
        IReadOnlyCollection<string>? own = null) =>
        SectorOwnership.FindCovered(Profile, controllers, own ?? []);

    [Fact]
    public void AReportedSector_GoesToTheControllerWhoReportedIt()
    {
        var covered = Find([new OnlineController("ML-HUO_CTR", ["HUO", "ARL", "ELW"])]);

        covered.ShouldBe([
            new CoveredSector("ARL", "ML-ARL_CTR", "ML-HUO_CTR"),
            new CoveredSector("ELW", "ML-ELW_CTR", "ML-HUO_CTR"),
        ]);
    }

    [Fact]
    public void ASectorNobodyReported_GoesToTheSmallestOnlineSectorResponsibleForIt()
    {
        var covered = Find([new OnlineController("ML-ASP_CTR", null), new OnlineController("ML-BIK_CTR", null)]);

        covered.ShouldBe([
            new CoveredSector("ARL", "ML-ARL_CTR", "ML-BIK_CTR"),
            new CoveredSector("ELW", "ML-ELW_CTR", "ML-BIK_CTR"),
            new CoveredSector("HUO", "ML-HUO_CTR", "ML-ASP_CTR"),
        ]);
    }

    [Fact]
    public void AControllerWhoReportedTheirSectors_IsNotGivenOthers_ByTheProfile()
    {
        var covered = Find([new OnlineController("ML-ASP_CTR", ["ASP", "HUO"])]);

        covered.ShouldBe([new CoveredSector("HUO", "ML-HUO_CTR", "ML-ASP_CTR")]);
    }

    [Fact]
    public void AnEmptyReport_CountsAsNoReport()
    {
        var covered = Find([new OnlineController("ML-BIK_CTR", [])]);

        covered.Select(c => c.Name).ShouldBe(["ARL", "ELW"]);
    }

    [Fact]
    public void ASectorWhosePositionIsOnline_IsLeftOut_EvenIfAnotherControllerReportedIt()
    {
        var covered = Find([
            new OnlineController("ML-ARL_CTR", null),
            new OnlineController("ML-BIK_CTR", ["BIK", "ARL", "ELW"]),
        ]);

        covered.ShouldBe([new CoveredSector("ELW", "ML-ELW_CTR", "ML-BIK_CTR")]);
    }

    [Fact]
    public void ASectorThisControllerOwns_IsLeftOut()
    {
        var covered = Find([new OnlineController("ML-BIK_CTR", null)], own: ["ELW"]);

        covered.Select(c => c.Name).ShouldBe(["ARL"]);
    }

    [Fact]
    public void ASectorNobodyHas_IsLeftOut()
    {
        Find([new OnlineController("SY_APP", null)]).ShouldBeEmpty();
    }

    [Fact]
    public void Callsigns_AndSectorNames_MatchWhateverTheirCase()
    {
        var covered = Find([new OnlineController("ml-bik_ctr", null), new OnlineController("ML-HUO_CTR", ["huo", "asp"])]);

        covered.ShouldBe([
            new CoveredSector("ARL", "ML-ARL_CTR", "ml-bik_ctr"),
            new CoveredSector("ELW", "ML-ELW_CTR", "ml-bik_ctr"),
            new CoveredSector("ASP", "ML-ASP_CTR", "ML-HUO_CTR"),
        ]);
    }
}
