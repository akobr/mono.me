using _42.Platform.Storyteller.Features;
using static _42.Platform.Storyteller.Backend.Core.UnitTests.Features.PlanTestDocuments;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Features;

public class PlanEvaluationTests
{
    private const string Org = "acme";

    private static readonly DateTimeOffset Introduced = Day("2027-02-01");
    private static readonly PlanEvaluation Evaluation = new(Introduced, 60);

    // The table of the issue.
    [Theory]
    [InlineData("PersonalFree", OrganizationTypes.Personal, "FederatedMachines", "")]
    [InlineData("PersonalPlus", OrganizationTypes.Personal, "FederatedMachines,Certificates,Byok", "ExternalStores")]
    [InlineData("CommercialFree", OrganizationTypes.Commercial, "", "")]
    [InlineData("CommercialStarter", OrganizationTypes.Commercial, "FederatedMachines", "")]
    [InlineData("CommercialBusiness", OrganizationTypes.Commercial, "FederatedMachines,Certificates,Byok,Hyok", "Hsm,ExternalStores,Sso")]
    public void APlan_HasItsFeatures(string plan, string type, string included, string addOns)
    {
        var now = Day("2027-03-01");

        var result = Evaluation.Evaluate(Org, new OrganizationPlanFacts(type), Catalog(), Subscription(plan), now);

        (result.State, result.Name, result.EvaluatedAt).ShouldBe((PlanState.Current, plan, now));
        Included(result).ShouldBe(included);
        string.Join(',', result.Features.Where(feature => feature is { IsIncluded: false, IsAddOn: true }).Select(feature => feature.Name)).ShouldBe(addOns);
        result.Includes(PlatformFeatures.ApiKeys).ShouldBeTrue("no plan decides about API keys");
        result.Includes(null).ShouldBeTrue("nor about public and standard pairs");
    }

    [Theory]
    [InlineData(OrganizationTypes.Personal, "PersonalFree", "FederatedMachines")]
    [InlineData(OrganizationTypes.Commercial, "CommercialFree", "")]
    public void WithoutAPlan_TheFreeOneOfTheTypeDecides(string type, string plan, string included)
    {
        var result = Evaluation.Evaluate(Org, new OrganizationPlanFacts(type), Catalog(), PlanSubscription.None, Day("2027-03-01"));

        (result.State, result.Name, result.Title, result.ExpiresAt).ShouldBe((PlanState.Current, plan, "Free", null));
        Included(result).ShouldBe(included);
    }

    [Fact]
    public void APlan_EndsAtItsExpiry()
    {
        var subscription = Subscription("CommercialBusiness", expiresAt: Day("2027-06-01"));

        var before = Evaluation.Evaluate(Org, Commercial(), Catalog(), subscription, Day("2027-06-01").AddTicks(-1));
        var after = Evaluation.Evaluate(Org, Commercial(), Catalog(), subscription, Day("2027-06-01"));

        (before.Name, before.ExpiresAt).ShouldBe(("CommercialBusiness", Day("2027-06-01")));
        before.Find(PlatformFeatures.Byok)!.ExpiresAt.ShouldBe(Day("2027-06-01"));
        (after.Name, after.ExpiresAt).ShouldBe(("CommercialFree", null));
        after.Includes(PlatformFeatures.Byok).ShouldBeFalse();
        after.Find(PlatformFeatures.FederatedMachines)!.WorksUntil.ShouldBe(Day("2027-06-01").AddDays(60));
    }

    [Fact]
    public void AnAddOn_CountsWithAnyPlan_UntilItsOwnExpiry()
    {
        var trial = Day("2027-04-01");
        var free = Subscription(null, null, null, ("Hsm", trial));

        var during = Evaluation.Evaluate(Org, Commercial(), Catalog(), free, Day("2027-03-01"));
        var after = Evaluation.Evaluate(Org, Commercial(), Catalog(), free, trial);

        during.Name.ShouldBe("CommercialFree");
        during.Find(PlatformFeatures.Hsm).ShouldBe(new PlanFeature(PlatformFeatures.Hsm, true, true, trial));
        after.Includes(PlatformFeatures.Hsm).ShouldBeFalse();
        after.Find(PlatformFeatures.Hsm)!.WorksUntil.ShouldBe(trial.AddDays(60));
    }

    [Theory]
    [InlineData("2027-06-01", "2027-08-01", "2027-08-01")]
    [InlineData("2027-06-01", null, null)]
    [InlineData(null, "2027-08-01", null)]
    [InlineData("2027-09-01", "2027-08-01", "2027-09-01")]
    public void AFeatureOfThePlanAndOfAnAddOn_EndsWithTheLater(string? planEnds, string? addOnEnds, string? ends)
    {
        var subscription = Subscription("CommercialStarter", null, planEnds is null ? null : Day(planEnds), ("FederatedMachines", addOnEnds is null ? null : Day(addOnEnds)));

        var feature = Evaluation.Evaluate(Org, Commercial(), Catalog(), subscription, Day("2027-03-01")).Find(PlatformFeatures.FederatedMachines)!;

        feature.ShouldBe(new PlanFeature(PlatformFeatures.FederatedMachines, true, false, ends is null ? null : Day(ends)));
    }

    // Switching to commercial ends the personal plan, also while the document still names it.
    [Fact]
    public void APlanOfTheOtherType_DoesNotCount()
    {
        var recorded = new OrganizationPlanRecord { Plan = "PersonalPlus", Features = [PlatformFeatures.FederatedMachines, PlatformFeatures.Certificates, PlatformFeatures.Byok], SeenAt = Day("2027-03-01") };
        var facts = new OrganizationPlanFacts(OrganizationTypes.Commercial, Day("2027-02-10"), Day("2027-05-01"), recorded);

        var result = Evaluation.Evaluate(Org, facts, Catalog(Day("2027-01-01")), Subscription("PersonalPlus", Day("2027-02-20")), Day("2027-05-20"));

        (result.State, result.Name).ShouldBe((PlanState.Current, "CommercialFree"));
        Included(result).ShouldBeEmpty();
        result.Find(PlatformFeatures.FederatedMachines)!.WorksUntil.ShouldBe(Day("2027-05-01").AddDays(60), "it ended with the switch, not when somebody looked");
    }

    // A document that was saved before the organization existed is a leftover of an earlier one of the same name.
    [Fact]
    public void ADocumentOlderThanTheOrganization_DoesNotCount()
    {
        var facts = new OrganizationPlanFacts(OrganizationTypes.Commercial, Day("2027-05-01"));

        var result = Evaluation.Evaluate(Org, facts, Catalog(), Subscription("CommercialBusiness", Day("2027-04-30"), null, ("Hsm", null)), Day("2027-05-20"));
        var assignedAgain = Evaluation.Evaluate(Org, facts, Catalog(), Subscription("CommercialBusiness", Day("2027-05-02")), Day("2027-05-20"));

        result.Name.ShouldBe("CommercialFree");
        Included(result).ShouldBeEmpty();
        assignedAgain.Name.ShouldBe("CommercialBusiness");
    }

    // The leftover is no reason to complain about a plan that has no definition any more either.
    [Theory]
    [InlineData("2027-04-30", null, PlanState.Current)] // of an earlier organization
    [InlineData("2027-05-02", "2027-05-10", PlanState.Current)] // over
    [InlineData("2027-05-02", "2027-06-10", PlanState.Unknown)]
    [InlineData("2027-05-02", null, PlanState.Unknown)]
    public void APlanWithoutADefinition_IsAMistakeOnlyWhileItCounts(string savedAt, string? expiresAt, PlanState state)
    {
        var facts = new OrganizationPlanFacts(OrganizationTypes.Commercial, Day("2027-05-01"));
        var subscription = Subscription("Retired", Day(savedAt), expiresAt is null ? null : Day(expiresAt));

        var result = Evaluation.Evaluate(Org, facts, Catalog(), subscription, Day("2027-05-20"));

        result.State.ShouldBe(state);
        PlanEvaluation.FindUndefinedPlan(facts, Catalog(), subscription, Day("2027-05-20")).ShouldBe(state == PlanState.Unknown ? "Retired" : null);
        PlanEvaluation.FindUndefinedPlan(facts, null, subscription, Day("2027-05-20")).ShouldBeNull("nothing is known about any plan then");
    }

    // What it included isn't known any more, so every feature may have ended with it.
    [Fact]
    public void AnExpiredPlanWithoutADefinition_EndedAtItsExpiry()
    {
        Evaluation.Evaluate(Org, Commercial(), Catalog(), Subscription("Retired", expiresAt: Day("2027-05-10")), Day("2027-05-20"))
            .Find(PlatformFeatures.FederatedMachines)!.WorksUntil.ShouldBe(Day("2027-05-10").AddDays(60));
    }

    // The 60 days of what existed before the plans count from their introduction, and of a later organization from its
    // creation.
    [Theory]
    [InlineData(null, "2027-02-01")]
    [InlineData("2026-11-01", "2027-02-01")]
    [InlineData("2027-04-01", "2027-04-01")]
    public void WithoutATrace_AFeatureEndedWithTheIntroductionOrTheCreation(string? createdAt, string endedAt)
    {
        var facts = new OrganizationPlanFacts(OrganizationTypes.Commercial, createdAt is null ? null : Day(createdAt));

        Evaluation.Evaluate(Org, facts, Catalog(), PlanSubscription.None, Day("2027-05-01"))
            .Find(PlatformFeatures.FederatedMachines)!.WorksUntil.ShouldBe(Day(endedAt).AddDays(60));
    }

    // Nobody asked for the plan of the organization before it changed, so nothing says what it had until then.
    [Theory]
    [InlineData("2027-04-01", null, null, "2027-04-01")]
    [InlineData(null, "2027-04-10", null, "2027-04-10")]
    [InlineData(null, null, "2027-04-20", "2027-04-20")]
    [InlineData("2027-04-01", "2027-04-10", "2027-04-05", "2027-04-10")]
    [InlineData("2027-01-05", "2027-01-10", "2027-01-15", "2027-02-01")]
    public void WithoutARecord_AFeatureEndedWithTheLastChange(string? typeChanged, string? assigned, string? defined, string endedAt)
    {
        var facts = new OrganizationPlanFacts(OrganizationTypes.Commercial, null, typeChanged is null ? null : Day(typeChanged));
        var subscription = assigned is null ? PlanSubscription.None : Subscription("CommercialFree", Day(assigned));

        Evaluation.Evaluate(Org, facts, Catalog(defined is null ? null : Day(defined)), subscription, Day("2027-05-01"))
            .Find(PlatformFeatures.FederatedMachines)!.WorksUntil.ShouldBe(Day(endedAt).AddDays(60));
    }

    // Also when a plan ended before the plans were introduced: nobody gets less than the 60 days.
    [Fact]
    public void AnEndBeforeTheIntroduction_CountsFromTheIntroduction()
    {
        Evaluation.Evaluate(Org, Commercial(), Catalog(), Subscription("CommercialStarter", expiresAt: Day("2027-01-05")), Day("2027-02-15"))
            .Find(PlatformFeatures.FederatedMachines)!.WorksUntil.ShouldBe(Introduced.AddDays(60));
    }

    [Theory]
    [InlineData("2027-04-10", null, "2027-04-10")] // the operator assigned a smaller plan
    [InlineData("2027-04-10", "2027-04-12", "2027-04-12")] // both: the later, never at the cost of a machine
    [InlineData(null, null, "2027-04-20")] // the document is gone and doesn't say when
    [InlineData(null, "2027-04-12", "2027-04-20")] // also when the definitions changed before
    [InlineData("2027-02-20", null, "2027-04-20")] // an old change can't be the reason
    public void ATakenAwayFeature_EndedWithTheChange(string? subscriptionChanged, string? definitionsChanged, string endedAt)
    {
        var record = new OrganizationPlanRecord { Plan = "CommercialStarter", Features = [PlatformFeatures.FederatedMachines], IsAssigned = true, SeenAt = Day("2027-03-01") };
        var subscription = subscriptionChanged is null ? PlanSubscription.None : Subscription("CommercialFree", Day(subscriptionChanged));

        var result = Evaluation.Evaluate(Org, Commercial(record), Catalog(definitionsChanged is null ? null : Day(definitionsChanged)), subscription, Day("2027-04-20"));

        result.Find(PlatformFeatures.FederatedMachines)!.WorksUntil.ShouldBe(Day(endedAt).AddDays(60));
    }

    [Fact]
    public void AFeatureThatLeftThePlan_EndedWithTheDefinition()
    {
        var record = new OrganizationPlanRecord { Plan = "CommercialStarter", Features = [PlatformFeatures.FederatedMachines], SeenAt = Day("2027-03-01") };
        var smaller = PlanCatalog.Parse(Read(Definitions.Replace("""{ "Title": "Starter", "OrganizationType": "Commercial", "Features": { "FederatedMachines": "Included" } }""", """{ "Title": "Starter", "OrganizationType": "Commercial", "Features": {} }""")), Day("2027-04-12"));

        var result = Evaluation.Evaluate(Org, Commercial(record), smaller, Subscription("CommercialStarter", Day("2027-02-20")), Day("2027-04-20"));

        (result.Name, result.Includes(PlatformFeatures.FederatedMachines)).ShouldBe(("CommercialStarter", false));
        result.Find(PlatformFeatures.FederatedMachines)!.WorksUntil.ShouldBe(Day("2027-04-12").AddDays(60));
    }

    // Nothing was assigned when the plan was recorded, so the definitions say when and not a document that is gone.
    [Theory]
    [InlineData(false, "2027-04-12")]
    [InlineData(true, "2027-04-20")] // an add-on that is gone, which may have been this feature
    public void AFeatureThatLeftTheFreePlan_EndedWithTheDefinition(bool isAssigned, string endedAt)
    {
        var record = new OrganizationPlanRecord { Plan = "PersonalFree", Features = [PlatformFeatures.FederatedMachines], IsAssigned = isAssigned, SeenAt = Day("2027-03-01") };
        var smaller = PlanCatalog.Parse(Read(Definitions.Replace(""" "IsFree": true, "Features": { "FederatedMachines": "Included" }""", """ "IsFree": true, "Features": {}""")), Day("2027-04-12"));

        var result = Evaluation.Evaluate(Org, new OrganizationPlanFacts(OrganizationTypes.Personal, Record: record), smaller, PlanSubscription.None, Day("2027-04-20"));

        (result.Name, result.Includes(PlatformFeatures.FederatedMachines)).ShouldBe(("PersonalFree", false));
        result.Find(PlatformFeatures.FederatedMachines)!.WorksUntil.ShouldBe(Day(endedAt).AddDays(60));
    }

    // The recorded end passed, but the document said something else by then.
    [Theory]
    [InlineData("2027-07-15", null, "2027-07-15")] // extended without an end, then taken away
    [InlineData("2027-05-20", "2027-07-01", "2027-07-01")] // extended to an end that passed too
    [InlineData("2027-05-20", "2027-06-01", "2027-06-01")] // another change of the document, the end is the same
    [InlineData("2027-02-20", null, "2027-06-01")] // changed before the record was made
    public void AnExtendedPlan_EndedWithTheLaterEnd(string savedAt, string? expiresAt, string endedAt)
    {
        var record = new OrganizationPlanRecord
        {
            Plan = "CommercialStarter",
            Features = [PlatformFeatures.FederatedMachines],
            ExpiresAt = new Dictionary<string, DateTimeOffset> { [PlatformFeatures.FederatedMachines] = Day("2027-06-01") },
            SeenAt = Day("2027-03-01"),
        };
        var subscription = expiresAt is null
            ? Subscription("CommercialFree", Day(savedAt))
            : Subscription("CommercialStarter", Day(savedAt), Day(expiresAt));

        Evaluation.Evaluate(Org, Commercial(record), Catalog(), subscription, Day("2027-07-20"))
            .Find(PlatformFeatures.FederatedMachines)!.WorksUntil.ShouldBe(Day(endedAt).AddDays(60));
    }

    [Fact]
    public void ARecordedEnd_StaysWhenTheDocumentsChangeAgain()
    {
        var record = new OrganizationPlanRecord { Plan = "CommercialFree", EndedAt = new Dictionary<string, DateTimeOffset> { [PlatformFeatures.FederatedMachines] = Day("2027-04-10") }, SeenAt = Day("2027-04-11") };

        var result = Evaluation.Evaluate(Org, Commercial(record), Catalog(Day("2027-05-01")), Subscription(null, Day("2027-05-02")), Day("2027-05-20"));

        result.Find(PlatformFeatures.FederatedMachines)!.WorksUntil.ShouldBe(Day("2027-04-10").AddDays(60));
    }

    // An organization that comes back and leaves again gets its 60 days again, from the second end.
    [Fact]
    public void TheRecord_FollowsThePlan()
    {
        var facts = Commercial();
        var starter = Subscription("CommercialStarter", Day("2027-03-01"));

        var first = Record(facts, starter, "2027-03-02");
        var ended = Record(facts with { Record = first }, Subscription("CommercialFree", Day("2027-04-01")), "2027-04-05");
        var again = Record(facts with { Record = ended }, Subscription("CommercialStarter", Day("2027-05-01"), Day("2027-07-01")), "2027-05-01");
        var expired = Evaluation.Evaluate(Org, facts with { Record = again }, Catalog(), Subscription("CommercialStarter", Day("2027-05-01"), Day("2027-07-01")), Day("2027-07-10"));

        (first.Plan, first.Features).ShouldSatisfyAllConditions(
            pair => pair.Plan.ShouldBe("CommercialStarter"),
            pair => pair.Features.ShouldBe([PlatformFeatures.FederatedMachines]));
        first.ExpiresAt.ShouldBeEmpty();
        first.IsAssigned.ShouldBeTrue();
        Record(facts, PlanSubscription.None, "2027-03-02").IsAssigned.ShouldBeFalse();
        ended.Features.ShouldBeEmpty();
        ended.EndedAt[PlatformFeatures.FederatedMachines].ShouldBe(Day("2027-04-01"));
        again.EndedAt.ShouldNotContainKey(PlatformFeatures.FederatedMachines);
        again.ExpiresAt[PlatformFeatures.FederatedMachines].ShouldBe(Day("2027-07-01"));
        expired.Find(PlatformFeatures.FederatedMachines)!.WorksUntil.ShouldBe(Day("2027-07-01").AddDays(60));

        first.SaysTheSameAs(first with { SeenAt = Day("2028-01-01") }).ShouldBeTrue();
        first.SaysTheSameAs(ended).ShouldBeFalse();
        first.SaysTheSameAs(first with { IsAssigned = false }).ShouldBeFalse();
        first.SaysTheSameAs(null).ShouldBeFalse();
    }

    // Written with Newtonsoft by the client of the store, read with System.Text.Json.
    [Fact]
    public void TheRecord_SurvivesTheTwoSerializersOfTheStore()
    {
        var record = new OrganizationPlanRecord
        {
            Plan = "CommercialBusiness",
            Features = [PlatformFeatures.Byok, PlatformFeatures.Hsm],
            ExpiresAt = new Dictionary<string, DateTimeOffset> { [PlatformFeatures.Hsm] = Day("2027-04-01") },
            EndedAt = new Dictionary<string, DateTimeOffset> { [PlatformFeatures.Certificates] = Day("2027-03-05").AddTicks(7) },
            IsAssigned = true,
            SeenAt = Day("2027-03-10"),
        };

        var text = Newtonsoft.Json.JsonConvert.SerializeObject(record);
        var read = System.Text.Json.JsonSerializer.Deserialize<OrganizationPlanRecord>(text)!;

        read.SaysTheSameAs(record).ShouldBeTrue(text);
        read.SeenAt.ShouldBe(record.SeenAt);
    }

    public static TheoryData<string> UnreadableDocuments => ["definitions", "subscription", "unknown plan"];

    [Theory]
    [MemberData(nameof(UnreadableDocuments))]
    public void UnreadableDocuments_LeaveTheLastKnownPlan(string unreadable)
    {
        var record = new OrganizationPlanRecord
        {
            Plan = "CommercialBusiness",
            Features = [PlatformFeatures.FederatedMachines, PlatformFeatures.Byok, PlatformFeatures.Hsm],
            ExpiresAt = new Dictionary<string, DateTimeOffset> { [PlatformFeatures.Hsm] = Day("2027-04-01") },
            EndedAt = new Dictionary<string, DateTimeOffset> { [PlatformFeatures.Certificates] = Day("2027-03-05") },
            SeenAt = Day("2027-03-10"),
        };
        var (catalog, subscription) = Unreadable(unreadable);

        var result = Evaluation.Evaluate(Org, Commercial(record), catalog, subscription, Day("2027-05-01"));

        (result.State, result.Name).ShouldBe((PlanState.LastKnown, "CommercialBusiness"));
        Included(result).ShouldBe("FederatedMachines,Byok", "an add-on ends by its date also then");
        result.Find(PlatformFeatures.Certificates)!.WorksUntil.ShouldBe(Day("2027-03-05").AddDays(60));
        result.Find(PlatformFeatures.Hsm)!.WorksUntil.ShouldBe(Day("2027-04-01").AddDays(60));
        Evaluation.ToRecord(result, Day("2027-05-01")).ShouldBeNull("the last known plan is no news");
    }

    [Theory]
    [MemberData(nameof(UnreadableDocuments))]
    public void WithoutALastKnownPlan_NewThingsFollowTheFreePlanAndExistingOnesGoOn(string unreadable)
    {
        var (catalog, subscription) = Unreadable(unreadable);

        var commercial = Evaluation.Evaluate(Org, Commercial(), catalog, subscription, Day("2028-05-01"));
        var personal = Evaluation.Evaluate(Org, new OrganizationPlanFacts(OrganizationTypes.Personal), catalog, subscription, Day("2028-05-01"));

        (commercial.State, commercial.Name).ShouldBe((PlanState.Unknown, null));
        Included(commercial).ShouldBeEmpty();
        Included(personal).ShouldBe("FederatedMachines");
        commercial.Features.ShouldAllBe(feature => feature.WorksUntil == null);
        Evaluation.ToRecord(commercial, Day("2028-05-01")).ShouldBeNull();
    }

    [Fact]
    public void Unlimited_IncludesEverything()
    {
        var plan = OrganizationPlan.Unlimited(Org);

        plan.State.ShouldBe(PlanState.None);
        plan.Features.Select(feature => feature.Name).ShouldBe(PlatformFeatures.DecidedByPlan);
        plan.Features.ShouldAllBe(feature => feature.IsIncluded);
    }

    private static (PlanCatalog? Catalog, PlanSubscription? Subscription) Unreadable(string what)
    {
        return what switch
        {
            "definitions" => (null, Subscription("CommercialBusiness")),
            "subscription" => (Catalog(), null),
            _ => (Catalog(), Subscription("Enterprise")),
        };
    }

    private static OrganizationPlanRecord Record(OrganizationPlanFacts facts, PlanSubscription subscription, string day)
    {
        return Evaluation.ToRecord(Evaluation.Evaluate(Org, facts, Catalog(), subscription, Day(day)), Day(day)).ShouldNotBeNull();
    }

    private static OrganizationPlanFacts Commercial(OrganizationPlanRecord? record = null) => new(OrganizationTypes.Commercial, Record: record);

    private static string Included(OrganizationPlan plan) => string.Join(',', plan.Features.Where(feature => feature.IsIncluded).Select(feature => feature.Name));

    private static DateTimeOffset Day(string text) => DateTimeOffset.Parse($"{text}T00:00:00Z");
}
