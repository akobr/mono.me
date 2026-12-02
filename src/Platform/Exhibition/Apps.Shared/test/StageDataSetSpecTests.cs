using System.IO.Abstractions;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// The proof that the stage is faithful: it gives what the spec of the data set says the platform gives (its section
// 9, "How the documents combine"). The two documents the spec prints in full are compared member by member.
public class StageDataSetSpecTests
{
    private const string CountdownEnd = "social.countdown.endsAt";

    private static readonly DateTimeOffset Now = ExhibitStage.BaselineNow;

    private readonly IFileSystem _fileSystem = new FileSystem();
    private readonly ExhibitStage _stage;

    public StageDataSetSpecTests()
    {
        _stage = ExhibitStage.Load(_fileSystem);
    }

    [Theory]
    [InlineData("uxe.acme.cad.anvil-logistics.gravity-suspension-worker")]
    [InlineData("exe.globex.social.doomsday-ux")]
    public async Task ResolvedDocument_IsTheOneTheSpecPrints(string key)
    {
        var printed = DataSetSpec.ReadResolvedDocument(_fileSystem, key);

        var resolved = await _stage.ResolveAsync(key, Now);

        // the end of the countdown is the time of the read plus seven days, so the printed one is of its own day
        JsonDifferences.Find(printed, resolved, path => path == CountdownEnd).ShouldBeEmpty();
    }

    [Fact]
    public async Task ResolvedDocument_KeepsTheOrderOfTheMembersTheSpecPrints()
    {
        var printed = DataSetSpec.ReadResolvedDocument(_fileSystem, "exe.globex.social.doomsday-ux");

        var resolved = await _stage.ResolveAsync("exe.globex.social.doomsday-ux", Now);

        resolved.Properties().Select(property => property.Name).ShouldBe(printed.Properties().Select(property => property.Name));
        resolved["social"]!.Children<JProperty>().Select(property => property.Name)
            .ShouldBe(printed["social"]!.Children<JProperty>().Select(property => property.Name));
    }

    [Fact]
    public async Task TheCountdown_EndsSevenDaysAfterTheRead()
    {
        var resolved = await _stage.ResolveAsync("exe.globex.social.doomsday-ux", Now);

        DateTimeOffset.Parse(resolved.SelectToken(CountdownEnd)!.Value<string>()!, System.Globalization.CultureInfo.InvariantCulture)
            .ShouldBe(Now.AddDays(7));
    }

    // Every binding of the set resolves on every annotation it is inherited to; only the secret stays as it is stored,
    // on the two nodes of LairForce CRM, because no reader of the stage may read it.
    [Fact]
    public async Task EveryAnnotation_Resolves_AndOnlyTheSecretStaysAsStored()
    {
        var unresolved = new List<string>();

        foreach (var key in _stage.AnnotationKeys)
        {
            var resolved = await _stage.ResolveAsync(key, Now);

            unresolved.AddRange(resolved.Descendants().OfType<JValue>()
                .Where(value => value.Type == JTokenType.String && value.Value<string>()!.StartsWith('@'))
                .Select(value => $"{key}: {value.Path} = {value.Value<string>()}"));
            resolved.Descendants().OfType<JProperty>().ShouldNotContain(property => property.Name == "$binding", key);
        }

        unresolved.ShouldBe(
        [
            "exe.globex.crm.talent-acquisition: crm.ransom.escrowPin = @secret(globex.lairforce.escrowPin)",
            "usg.globex.crm: crm.ransom.escrowPin = @secret(globex.lairforce.escrowPin)",
        ]);
    }

    // "The gravity paradox": the Company reaches an AppUsage through the Application and again through the
    // Department, so its scalar comes back over the Application's.
    [Theory]
    [InlineData("sbt.acme", "optional")]
    [InlineData("usg.acme.cad", "disabled")]
    [InlineData("cnt.acme.anvil-logistics", "optional")]
    [InlineData("exe.acme.cad.anvil-logistics", "optional")]
    [InlineData("uxe.acme.cad.anvil-logistics.gravity-suspension-worker", "suspended-until-looked-down")]
    public async Task TheCompany_IsMergedAgainThroughTheDepartment(string key, string gravity)
    {
        var resolved = await _stage.ResolveAsync(key, Now);

        resolved.SelectToken("physics.gravity")!.Value<string>().ShouldBe(gravity);
    }

    // "Late binding": @config reads the document of the node that is read.
    [Theory]
    [InlineData("rst.hr", 20)]
    [InlineData("usg.acme.hr", 25)]
    [InlineData("exe.acme.hr.rocket-skates", 30)]
    [InlineData("exe.acme.hr.tunnel-painting", 22)]
    [InlineData("exe.acme.hr.anvil-logistics", 27)]
    [InlineData("usg.globex.hr", 35)]
    [InlineData("exe.globex.hr.talent-acquisition", 35)]
    public async Task TotalLeaveDays_FollowEveryOverrideBelowTheSolution(string key, int totalDays)
    {
        var resolved = await _stage.ResolveAsync(key, Now);

        resolved.SelectToken("hr.leave.totalDays")!.Value<double>().ShouldBe(totalDays);
    }

    [Theory]
    [InlineData("rst.crm", "TKT-000000")]
    [InlineData("usg.acme.crm", "BOOM-000000")]
    [InlineData("exe.acme.crm.rocket-skates", "BOOM-000000")]
    [InlineData("exe.acme.crm.tunnel-painting", "BOOM-000000")]
    [InlineData("usg.globex.crm", "DEMAND-000000")]
    [InlineData("exe.globex.crm.talent-acquisition", "HIRE-000000")]
    public async Task TicketNumberFormat_FollowsThePrefixOfTheNode(string key, string numberFormat)
    {
        var resolved = await _stage.ResolveAsync(key, Now);

        resolved.SelectToken("crm.tickets.numberFormat")!.Value<string>().ShouldBe(numberFormat);
    }

    [Theory]
    [InlineData("exe.acme.hr.rocket-skates", 26)]
    [InlineData("exe.acme.hr.anvil-logistics", 43)]
    [InlineData("exe.globex.crm.talent-acquisition", 128)]
    public async Task Seats_AreArithmeticOnAnnotationValues(string key, int seats)
    {
        var resolved = await _stage.ResolveAsync(key, Now);

        resolved.SelectToken("appUsage.seats")!.Value<double>().ShouldBe(seats);
    }

    [Fact]
    public async Task OtherThingsToShow_AreThere()
    {
        var boomDesk = await _stage.ResolveAsync("usg.acme.crm", Now);
        var lairForce = await _stage.ResolveAsync("usg.globex.crm", Now);
        var skates = await _stage.ResolveAsync("exe.acme.crm.rocket-skates", Now);
        var department = await _stage.ResolveAsync("cnt.acme.rocket-skates", Now);

        skates.SelectToken("crm.routing.priority")!.Value<string>().ShouldBe("critical");
        boomDesk.SelectToken("application.apiKeyReference")!.Value<string>().ShouldBe("kv://acme-vault/boomdesk-api-key");
        lairForce.SelectToken("crm.ransom.escrowPin")!.Value<string>().ShouldBe("@secret(globex.lairforce.escrowPin)");

        // a null that is new stays, everywhere below the Department
        department.SelectToken("propulsion.brakes")!.Type.ShouldBe(JTokenType.Null);
        skates.SelectToken("propulsion.brakes")!.Type.ShouldBe(JTokenType.Null);
    }

    // The templates are gated per Company: the other one gets an empty object.
    [Theory]
    [InlineData("exe.acme.hr.rocket-skates", true, false)]
    [InlineData("exe.globex.hr.talent-acquisition", false, true)]
    public async Task Templates_AreFilledForTheirCompanyOnly(string key, bool isAcme, bool isGlobex)
    {
        var resolved = await _stage.ResolveAsync(key, Now);

        resolved["toonSafety"]!.HasValues.ShouldBe(isAcme);
        resolved["lairCompliance"]!.HasValues.ShouldBe(isGlobex);
        resolved["cypressCreek"]!.HasValues.ShouldBe(isGlobex);
    }
}
