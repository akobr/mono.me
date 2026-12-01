using System.IO.Abstractions;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Storyteller;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// The first catalog of scenarios (section 4.1 of the exhibition's spec): each effect it promises follows from its
// write, with the values before and after. The paths here are those of the resolved documents; the applications map
// them to the paths of their settings.
public class StageCatalogEffectsTests
{
    private const string RocketSkatesCrm = "exe.acme.crm.rocket-skates";
    private const string TunnelPaintingCrm = "exe.acme.crm.tunnel-painting";
    private const string TalentAcquisitionCrm = "exe.globex.crm.talent-acquisition";
    private const string AnvilLogisticsCad = "exe.acme.cad.anvil-logistics";
    private const string GravityWorker = "uxe.acme.cad.anvil-logistics.gravity-suspension-worker";
    private const string DoomsdayUxSocial = "exe.globex.social.doomsday-ux";
    private const string TalentAcquisitionSocial = "exe.globex.social.talent-acquisition";

    private static readonly DateTimeOffset Now = ExhibitStage.BaselineNow;

    private static readonly string[] ToonDayHr = ["exe.acme.hr.anvil-logistics", "exe.acme.hr.rocket-skates", "exe.acme.hr.tunnel-painting"];

    private readonly ExhibitStage _stage = ExhibitStage.Load(new FileSystem());

    [Fact]
    public async Task Kaboom_ThePrefixOfTheApplication_RenamesTheTicketsOfBothDepartments()
    {
        (await ReadAsync<string>(RocketSkatesCrm, "crm.tickets.prefix")).ShouldBe("BOOM");
        (await ReadAsync<string>(RocketSkatesCrm, "crm.tickets.numberFormat")).ShouldBe("BOOM-000000");

        _stage.PatchConfiguration("usg.acme.crm", Replace("/crm/tickets/prefix", "KABOOM")).ShouldBeTrue();

        foreach (var key in new[] { RocketSkatesCrm, TunnelPaintingCrm })
        {
            (await ReadAsync<string>(key, "crm.tickets.prefix")).ShouldBe("KABOOM");
            (await ReadAsync<string>(key, "crm.tickets.numberFormat")).ShouldBe("KABOOM-000000");
        }

        (await ReadAsync<string>(TalentAcquisitionCrm, "crm.tickets.prefix")).ShouldBe("HIRE");
        (await ReadAsync<string>(TalentAcquisitionCrm, "crm.tickets.numberFormat")).ShouldBe("HIRE-000000");
    }

    [Fact]
    public async Task SlowSkates_TheTopSpeedOfTheDepartment_LowersThePriorityOfItsTickets()
    {
        (await ReadAsync<string>(RocketSkatesCrm, "crm.routing.priority")).ShouldBe("critical");

        _stage.PatchAnnotation("cnt.acme.rocket-skates", new JObject { ["Values"] = new JObject { ["topSpeedKmh"] = 900 } }).ShouldBeTrue();

        (await ReadAsync<string>(RocketSkatesCrm, "crm.routing.priority")).ShouldBe("high");

        // the other Department of BoomDesk has no rule, so no priority of its own
        (await _stage.ResolveAsync(TunnelPaintingCrm, Now)).SelectToken("crm.routing.priority").ShouldBeNull();
    }

    [Fact]
    public void ContractOver_ADisabledAppUsage_IsNotActive()
    {
        _stage.GetStatus(RocketSkatesCrm, Now).ShouldBe(AnnotationStatus.Active);

        _stage.PatchAnnotation(RocketSkatesCrm, new JObject { ["IsDisabled"] = true }).ShouldBeTrue();

        _stage.GetStatus(RocketSkatesCrm, Now).ShouldBe(AnnotationStatus.Disabled);
        _stage.GetStatus(TunnelPaintingCrm, Now).ShouldBe(AnnotationStatus.Active);

        _stage.PatchAnnotation(RocketSkatesCrm, new JObject { ["IsDisabled"] = false }).ShouldBeTrue();

        _stage.GetStatus(RocketSkatesCrm, Now).ShouldBe(AnnotationStatus.Active);
    }

    [Fact]
    public async Task HangTime_TheDelayOfTheDepartment_ReachesTheJobInstance()
    {
        (await ReadAsync<int>(GravityWorker, "job.suspend.hangTimeMs")).ShouldBe(3000);
        (await ReadAsync<int>(AnvilLogisticsCad, "physics.gravityDelayMs")).ShouldBe(3000);

        _stage.PatchConfiguration("cnt.acme.anvil-logistics", Replace("/physics/gravityDelayMs", 8000)).ShouldBeTrue();

        (await ReadAsync<int>(GravityWorker, "job.suspend.hangTimeMs")).ShouldBe(8000);
        (await ReadAsync<int>(AnvilLogisticsCad, "physics.gravityDelayMs")).ShouldBe(8000);
    }

    [Fact]
    public async Task GravityOn_TheGravityOfTheApplication_ReachesItsAppUsageAndTheJobInstance()
    {
        (await ReadAsync<double>(AnvilLogisticsCad, "cad.simulation.gravity")).ShouldBe(0);

        _stage.PatchConfiguration("usg.acme.cad", Replace("/cad/simulation/gravity", 9.81)).ShouldBeTrue();

        (await ReadAsync<double>(AnvilLogisticsCad, "cad.simulation.gravity")).ShouldBe(9.81);
        (await ReadAsync<double>(GravityWorker, "cad.simulation.gravity")).ShouldBe(9.81);
    }

    [Fact]
    public async Task NineLives_TheLivesOfTheApplication_ReachEveryToonDayHrDepartment()
    {
        foreach (var key in ToonDayHr)
        {
            (await ReadAsync<int>(key, "hr.survivalTracking.livesPerEmployee")).ShouldBe(9);
        }

        _stage.PatchConfiguration("usg.acme.hr", Replace("/hr/survivalTracking/livesPerEmployee", 3)).ShouldBeTrue();

        foreach (var key in ToonDayHr)
        {
            (await ReadAsync<int>(key, "hr.survivalTracking.livesPerEmployee")).ShouldBe(3);
        }

        // HammockHR tracks no survival
        (await _stage.ResolveAsync("exe.globex.hr.talent-acquisition", Now)).SelectToken("hr.survivalTracking").ShouldBeNull();
    }

    // The stage has no schemas, so it cannot refuse the first step of the scenario. The set's schema of ToonDayHR is
    // what refuses it: at most nine lives.
    [Fact]
    public void NineLives_TheSchemaOfToonDayHr_AllowsAtMostNineLives()
    {
        var fileSystem = new FileSystem();
        var path = fileSystem.Path.Combine(AppContext.BaseDirectory, ExhibitStage.DataSetFolderName, "schemas", "usg.acme.hr.schema.json");
        var lives = JObject.Parse(fileSystem.File.ReadAllText(path)).SelectToken("properties.hr.properties.survivalTracking.properties.livesPerEmployee")!;

        (lives.Value<string>("type"), lives.Value<int>("minimum"), lives.Value<int>("maximum")).ShouldBe(("integer", 1, 9));
    }

    [Theory]
    [InlineData("exe.acme.hr.anvil-logistics", 27, 32)]
    [InlineData("exe.acme.hr.rocket-skates", 30, 35)]
    [InlineData("exe.acme.hr.tunnel-painting", 22, 27)]
    [InlineData("exe.globex.hr.talent-acquisition", 35, 40)]
    public async Task MoreLeave_TheBaseDaysOfTheSolution_AddFiveDaysEverywhere(string key, int before, int after)
    {
        (await ReadAsync<double>(key, "hr.leave.totalDays")).ShouldBe(before);
        (await ReadAsync<int>(key, "hr.leave.baseDays")).ShouldBe(20);

        _stage.PatchConfiguration("rst.hr", Replace("/hr/leave/baseDays", 25)).ShouldBeTrue();

        (await ReadAsync<double>(key, "hr.leave.totalDays")).ShouldBe(after);
        (await ReadAsync<int>(key, "hr.leave.baseDays")).ShouldBe(25);
    }

    [Fact]
    public async Task WestCoast_ThePair_RenamesTheCountdownOfBothChannels()
    {
        (await ReadAsync<string>(DoomsdayUxSocial, "social.countdown.title")).ShouldBe("East Coast takeover");

        _stage.SetKeyValue("globex.takeover.target", "West Coast").ShouldBeTrue();

        foreach (var key in new[] { DoomsdayUxSocial, TalentAcquisitionSocial })
        {
            (await ReadAsync<string>(key, "social.countdown.title")).ShouldBe("West Coast takeover");
            (await ReadAsync<string>(key, "social.countdown.message")).ShouldBe("Only 7 days to go! (It is always 7 days to go.)");
        }

        // the same pair, read by the Company
        (await ReadAsync<string>(DoomsdayUxSocial, "ultimatums.target")).ShouldBe("West Coast");
    }

    [Fact]
    public async Task GifFreeze_TheQuotaOfTheAppUsage_StaysInItsChannel()
    {
        (await ReadAsync<int>(DoomsdayUxSocial, "appUsage.teamBuilding.gifQuotaPerDay")).ShouldBe(10);

        _stage.PatchConfiguration(DoomsdayUxSocial, Replace("/appUsage/teamBuilding/gifQuotaPerDay", 0)).ShouldBeTrue();

        (await ReadAsync<int>(DoomsdayUxSocial, "appUsage.teamBuilding.gifQuotaPerDay")).ShouldBe(0);
        (await ReadAsync<int>(TalentAcquisitionSocial, "appUsage.teamBuilding.gifQuotaPerDay")).ShouldBe(50);
        _stage.GetVersion(DoomsdayUxSocial).ShouldBe(2);
    }

    [Fact]
    public async Task RebrandAcme_TheColorOfTheCompany_TurnsEveryAcmeAppUsage_AndNoneOfGlobex()
    {
        var appUsages = _stage.AnnotationKeys.Where(key => key.StartsWith("exe.", StringComparison.Ordinal)).ToList();
        var acme = appUsages.Where(key => key.StartsWith("exe.acme.", StringComparison.Ordinal)).ToList();
        var globex = appUsages.Except(acme).ToList();
        (acme.Count, globex.Count).ShouldBe((6, 4));

        foreach (var key in acme)
        {
            (await ReadAsync<string>(key, "branding.primaryColor")).ShouldBe("#E8412C");
        }

        _stage.PatchAnnotation("sbt.acme", new JObject { ["Values"] = new JObject { ["brandColor"] = "#0E8A7D" } }).ShouldBeTrue();

        foreach (var key in acme)
        {
            (await ReadAsync<string>(key, "branding.primaryColor")).ShouldBe("#0E8A7D");
        }

        foreach (var key in globex)
        {
            (await ReadAsync<string>(key, "branding.primaryColor")).ShouldBe("#7A2BD1");
        }
    }

    // The baseline of the stage clears the two dates of the set, so every AppUsage is active for good.
    [Fact]
    public void Baseline_WithoutTheTwoExpiryDates_EveryAppUsageIsActiveInTwoYears()
    {
        var appUsages = _stage.AnnotationKeys.Where(key => key.StartsWith("exe.", StringComparison.Ordinal)).ToList();
        appUsages.Where(key => _stage.GetStatus(key, Now.AddYears(2)) != AnnotationStatus.Active)
            .ShouldBe([RocketSkatesCrm, DoomsdayUxSocial], ignoreOrder: true);

        _stage.PatchAnnotation(RocketSkatesCrm, new JObject { ["ExpiresAt"] = null }).ShouldBeTrue();
        _stage.PatchAnnotation(DoomsdayUxSocial, new JObject { ["ExpiresAt"] = null }).ShouldBeTrue();

        appUsages.ShouldAllBe(key => _stage.GetStatus(key, Now.AddYears(2)) == AnnotationStatus.Active);

        // the second time the baseline writes nothing
        _stage.PatchAnnotation(RocketSkatesCrm, new JObject { ["ExpiresAt"] = null }).ShouldBeFalse();
    }

    // A restore puts every document back, so a resolved read is what it was.
    [Fact]
    public async Task Restore_OfEveryWrite_GivesTheBaselineAgain()
    {
        var keys = _stage.AnnotationKeys.Where(key => key.StartsWith("exe.", StringComparison.Ordinal)).Append(GravityWorker).ToList();
        var baseline = new Dictionary<string, JObject>();

        foreach (var key in keys)
        {
            baseline[key] = await _stage.ResolveAsync(key, Now);
        }

        _stage.PatchConfiguration("usg.acme.crm", Replace("/crm/tickets/prefix", "KABOOM"));
        _stage.PatchAnnotation("cnt.acme.rocket-skates", new JObject { ["Values"] = new JObject { ["topSpeedKmh"] = 900 } });
        _stage.PatchConfiguration("cnt.acme.anvil-logistics", Replace("/physics/gravityDelayMs", 8000));
        _stage.PatchConfiguration("usg.acme.cad", Replace("/cad/simulation/gravity", 9.81));
        _stage.PatchConfiguration("usg.acme.hr", Replace("/hr/survivalTracking/livesPerEmployee", 3));
        _stage.PatchConfiguration("rst.hr", Replace("/hr/leave/baseDays", 25));
        _stage.SetKeyValue("globex.takeover.target", "West Coast");
        _stage.PatchConfiguration(DoomsdayUxSocial, Replace("/appUsage/teamBuilding/gifQuotaPerDay", 0));
        _stage.PatchAnnotation("sbt.acme", new JObject { ["Values"] = new JObject { ["brandColor"] = "#0E8A7D" } });

        _stage.PatchAnnotation("sbt.acme", new JObject { ["Values"] = new JObject { ["brandColor"] = "#E8412C" } }).ShouldBeTrue();
        _stage.PatchConfiguration(DoomsdayUxSocial, Replace("/appUsage/teamBuilding/gifQuotaPerDay", 10)).ShouldBeTrue();
        _stage.SetKeyValue("globex.takeover.target", "East Coast").ShouldBeTrue();
        _stage.PatchConfiguration("rst.hr", Replace("/hr/leave/baseDays", 20)).ShouldBeTrue();
        _stage.PatchConfiguration("usg.acme.hr", Replace("/hr/survivalTracking/livesPerEmployee", 9)).ShouldBeTrue();
        _stage.PatchConfiguration("usg.acme.cad", Replace("/cad/simulation/gravity", 0)).ShouldBeTrue();
        _stage.PatchConfiguration("cnt.acme.anvil-logistics", Replace("/physics/gravityDelayMs", 3000)).ShouldBeTrue();
        _stage.PatchAnnotation("cnt.acme.rocket-skates", new JObject { ["Values"] = new JObject { ["topSpeedKmh"] = 1200 } }).ShouldBeTrue();
        _stage.PatchConfiguration("usg.acme.crm", Replace("/crm/tickets/prefix", "BOOM")).ShouldBeTrue();

        foreach (var key in keys)
        {
            JToken.DeepEquals(await _stage.ResolveAsync(key, Now), baseline[key]).ShouldBeTrue(key);
        }

        // two versions per patched configuration and run
        _stage.GetVersion("usg.acme.crm").ShouldBe(3);
    }

    private static JArray Replace(string path, JToken value)
    {
        return [new JObject { ["op"] = "replace", ["path"] = path, ["value"] = value }];
    }

    private async Task<T> ReadAsync<T>(string key, string path)
    {
        var resolved = await _stage.ResolveAsync(key, Now);
        var token = resolved.SelectToken(path).ShouldNotBeNull($"{key} has no {path}");
        return token.Value<T>()!;
    }
}
