using _42.Platform.Storyteller.Features;
using static _42.Platform.Storyteller.Backend.Core.UnitTests.Features.PlanTestDocuments;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Features;

public class PlanDocumentsTests
{
    [Fact]
    public void Catalog_ReadsEveryPlan()
    {
        var modifiedAt = DateTimeOffset.Parse("2027-01-01T00:00:00Z");

        var catalog = Catalog(modifiedAt);

        catalog.Plans.Count.ShouldBe(5);
        catalog.ModifiedAt.ShouldBe(modifiedAt);
        catalog.Problems.ShouldBeEmpty();
        catalog.FreeOf(OrganizationTypes.Personal).Name.ShouldBe("PersonalFree");
        catalog.FreeOf(OrganizationTypes.Commercial).Name.ShouldBe("CommercialFree");

        var business = catalog.Find("commercialbusiness").ShouldNotBeNull();
        (business.Name, business.Title, business.OrganizationType, business.IsFree).ShouldBe(("CommercialBusiness", "Business", OrganizationTypes.Commercial, false));
        business.Included.ShouldBe([PlatformFeatures.FederatedMachines, PlatformFeatures.Certificates, PlatformFeatures.Byok, PlatformFeatures.Hyok]);
        business.AddOns.ShouldBe([PlatformFeatures.Hsm, PlatformFeatures.Sso, PlatformFeatures.ExternalStores]);
        catalog.Find("Enterprise").ShouldBeNull();
        catalog.Find(null).ShouldBeNull();
    }

    // The built-in free plans follow the table of the issue, so nothing changes when the definitions can't be read.
    [Theory]
    [InlineData(OrganizationTypes.Personal)]
    [InlineData(OrganizationTypes.Commercial)]
    public void BuiltInFreePlans_AreTheOnesOfTheDefinitions(string type)
    {
        var (builtIn, defined) = (PlanCatalog.BuiltIn.FreeOf(type), Catalog().FreeOf(type));

        (builtIn.Name, builtIn.Title, builtIn.OrganizationType, builtIn.IsFree).ShouldBe((defined.Name, defined.Title, defined.OrganizationType, defined.IsFree));
        builtIn.Included.ShouldBe(defined.Included);
        builtIn.AddOns.ShouldBe(defined.AddOns);
    }

    [Fact]
    public void Catalog_WithoutAFreePlanOfAType_TakesTheBuiltInOne()
    {
        var catalog = PlanCatalog.Parse(Read("""{ "Plans": { "Team": { "OrganizationType": "Commercial" } } }"""), null);

        catalog.FreeOf(OrganizationTypes.Commercial).Name.ShouldBe("CommercialFree");
        catalog.Find("Team")!.Title.ShouldBe("Team", "a plan without a title shows its name");
    }

    // A newer definition with a feature that this version doesn't know must not stop an older API.
    [Fact]
    public void Catalog_AnUnknownFeature_IsIgnoredAndReported()
    {
        var catalog = PlanCatalog.Parse(Read("""{ "plans": { "Team": { "organizationType": "Commercial", "features": { "byok": "Included", "Teleport": "Included", "ApiKeys": "Included" } } } }"""), null);

        catalog.Find("Team")!.Included.ShouldBe([PlatformFeatures.Byok]);
        catalog.Problems.Count.ShouldBe(2);
        catalog.Problems[0].ShouldContain("Plans.Team.Features.Teleport");
    }

    [Theory]
    [InlineData("{}", "There is no object Plans.")]
    [InlineData("""{ "Plans": [] }""", "There is no object Plans.")]
    [InlineData("""{ "Plans": { "Team": 1 } }""", "Plans.Team is no definition of a plan.")]
    [InlineData("""{ "Plans": { "Team": {} } }""", "Plans.Team.OrganizationType must be Personal or Commercial.")]
    [InlineData("""{ "Plans": { "Team": { "OrganizationType": "Trade" } } }""", "Plans.Team.OrganizationType must be Personal or Commercial.")]
    [InlineData("""{ "Plans": { "Team": { "OrganizationType": 1 } } }""", "Plans.Team.OrganizationType must be a text.")]
    [InlineData("""{ "Plans": { "Team": { "OrganizationType": "Personal", "IsFree": "yes" } } }""", "Plans.Team.IsFree must be true or false.")]
    [InlineData("""{ "Plans": { "Team": { "OrganizationType": "Personal", "Features": ["Byok"] } } }""", "Plans.Team.Features must be an object by the names of the features.")]
    [InlineData("""{ "Plans": { "Team": { "OrganizationType": "Personal", "Features": { "Byok": true } } } }""", "Plans.Team.Features.Byok must be Included or AddOn; a feature that the plan doesn't have is left out.")]
    [InlineData("""{ "Plans": { "A": { "OrganizationType": "Personal", "IsFree": true }, "B": { "OrganizationType": "Personal", "IsFree": true } } }""", "More than one plan is the free one of the type Personal: A, B.")]
    [InlineData("""{ "Plans": { "Team": { "OrganizationType": "Personal" }, "team": { "OrganizationType": "Personal" } } }""", "The plan Team is defined more than once.")]
    [InlineData("""{ "Plans": {}, "plans": {} }""", "Plans is given more than once: upper and lower case don't count.")]
    [InlineData("""{ "Plans": { "Team": { "OrganizationType": "Personal", "Features": { "Hyok": "Included", "hyok": "AddOn" } } } }""", "Plans.Team.Features.Hyok is given more than once: upper and lower case don't count.")]
    [InlineData("""{ "Plans": { "Team": { "OrganizationType": "Personal", "Features": {}, "features": { "Hyok": "Included" } } } }""", "Plans.Team.Features is given more than once: upper and lower case don't count.")]
    public void Catalog_AMistake_IsRefusedWithItsPlace(string text, string message)
    {
        Should.Throw<FormatException>(() => PlanCatalog.Parse(Read(text), null)).Message.ShouldBe(message);
    }

    [Fact]
    public void Subscription_ReadsThePlanAndTheAddOns()
    {
        var expiresAt = DateTimeOffset.Parse("2027-12-31T00:00:00Z");
        var trial = DateTimeOffset.Parse("2027-03-01T00:00:00Z");

        var subscription = Subscription("CommercialBusiness", expiresAt, expiresAt, ("hsm", trial), ("Sso", null));

        (subscription.Plan, subscription.ExpiresAt, subscription.ModifiedAt).ShouldBe(("CommercialBusiness", expiresAt, expiresAt));
        subscription.AddOns.ShouldBe(new Dictionary<string, DateTimeOffset?> { [PlatformFeatures.Hsm] = trial, [PlatformFeatures.Sso] = null }, ignoreOrder: true);
        subscription.Problems.ShouldBeEmpty();
    }

    // A date without a time zone is UTC on every host.
    [Theory]
    [InlineData("2027-12-31")]
    [InlineData("2027-12-31T00:00:00")]
    [InlineData("2027-12-31T01:00:00+01:00")]
    public void Subscription_ATime_IsReadAsUtc(string text)
    {
        PlanSubscription.Parse(Read($$"""{ "Subscription": { "ExpiresAt": "{{text}}" } }"""), null)
            .ExpiresAt.ShouldBe(DateTimeOffset.Parse("2027-12-31T00:00:00Z"));
    }

    // The configuration of a usage may hold other things, and its last change may be that the plan was taken out.
    [Fact]
    public void Subscription_WithoutTheMember_AssignsNothingButKeepsTheTime()
    {
        var modifiedAt = DateTimeOffset.Parse("2027-05-01T00:00:00Z");

        var subscription = PlanSubscription.Parse(Read("""{ "Region": "eu" }"""), modifiedAt);

        subscription.Plan.ShouldBeNull();
        subscription.AddOns.ShouldBeEmpty();
        subscription.ModifiedAt.ShouldBe(modifiedAt);
    }

    [Theory]
    [InlineData("""{ "Subscription": "CommercialBusiness" }""", "Subscription must be an object.")]
    [InlineData("""{ "Subscription": { "Plan": 1 } }""", "Subscription.Plan must be a text.")]
    [InlineData("""{ "Subscription": { "Plan": " " } }""", "Subscription.Plan must be a text.")]
    [InlineData("""{ "Subscription": { "ExpiresAt": "soon" } }""", "Subscription.ExpiresAt must be a date and time, such as 2027-12-31T00:00:00Z.")]
    [InlineData("""{ "Subscription": { "AddOns": ["Hsm"] } }""", "Subscription.AddOns must be an object by the names of the features.")]
    [InlineData("""{ "Subscription": { "AddOns": { "Hsm": true } } }""", "Subscription.AddOns.Hsm must be an object, with an ExpiresAt or empty.")]
    [InlineData("""{ "Subscription": { "AddOns": { "Hsm": { "ExpiresAt": 5 } } } }""", "Subscription.AddOns.Hsm.ExpiresAt must be a text.")]
    [InlineData("""{ "Subscription": { "ExpiresAt": "2027-12-31T00:00:00Z", "expiresAt": "2028-12-31T00:00:00Z" } }""", "Subscription.ExpiresAt is given more than once: upper and lower case don't count.")]
    [InlineData("""{ "Subscription": { "Plan": null, "plan": "CommercialBusiness" } }""", "Subscription.Plan is given more than once: upper and lower case don't count.")]
    [InlineData("""{ "Subscription": { "AddOns": { "Hsm": {}, "HSM": { "ExpiresAt": "2027-12-31T00:00:00Z" } } } }""", "Subscription.AddOns.Hsm is given more than once: upper and lower case don't count.")]
    public void Subscription_AMistake_IsRefusedWithItsPlace(string text, string message)
    {
        Should.Throw<FormatException>(() => PlanSubscription.Parse(Read(text), null)).Message.ShouldBe(message);
    }

    [Fact]
    public void Subscription_AnUnknownAddOn_IsIgnoredAndReported()
    {
        var subscription = Subscription(null, null, null, ("Teleport", null), ("Byok", null));

        subscription.AddOns.Keys.ShouldBe([PlatformFeatures.Byok]);
        subscription.Problems.ShouldHaveSingleItem().ShouldContain("Subscription.AddOns.Teleport");
    }

    [Theory]
    [InlineData(null, "42dotnet.main", "default", 60, "Plans:IntroducedAt must be a date and time with a time zone, such as 2027-02-01T00:00:00Z, while Plans:Enabled is true.")]
    [InlineData("2027-02-01T00:00:00", "42dotnet.main", "default", 60, "Plans:IntroducedAt must be a date and time with a time zone, such as 2027-02-01T00:00:00Z, while Plans:Enabled is true.")]
    [InlineData("2027-02-01T00:00:00Z", "42dotnet", "default", 60, "Plans:Project must name a project as organization.project.")]
    [InlineData("2027-02-01T00:00:00Z", "42dotnet.main.default", "default", 60, "Plans:Project must name a project as organization.project.")]
    [InlineData("2027-02-01T00:00:00Z", "42dotnet.main", "", 60, "Plans:View must name a view.")]
    [InlineData("2027-02-01T00:00:00Z", "42dotnet.main", "default", -1, "Plans:GraceDays must be between 0 and 3650.")]
    [InlineData("2027-02-01T00:00:00Z", "42dotnet.main", "default", 60, null)]
    [InlineData("2027-02-01T00:00:00+01:00", "42dotnet.main", "default", 0, null)]
    public void Options_AreValidated(string? introducedAt, string project, string view, int graceDays, string? problem)
    {
        PlanOptions.Validate(new PlanOptions { Enabled = true, IntroducedAt = introducedAt, Project = project, View = view, GraceDays = graceDays }).ShouldBe(problem);
    }

    [Fact]
    public void Options_TurnedOff_NeedNothing()
    {
        PlanOptions.Validate(new PlanOptions { Project = string.Empty }).ShouldBeNull();
        new PlanOptions().Enabled.ShouldBeFalse();
    }
}
