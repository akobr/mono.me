using System.Text.RegularExpressions;

using _42.Platform.Exhibition.Apps.Shared;

namespace _42.Platform.Exhibition.Apps.Hr.UnitTests;

// The rosters in the code: four employees per tenant, named by a fixed id.
public partial class RosterTests
{
    private static readonly HrApp App = new();

    public static TheoryData<string, string> Tenants => new()
    {
        { "acme", "anvil-logistics" },
        { "acme", "rocket-skates" },
        { "acme", "tunnel-painting" },
        { "globex", "talent-acquisition" },
        { "acme", "a-department-of-next-season" },
    };

    [Theory]
    [MemberData(nameof(Tenants))]
    public void ARoster_HasFourEmployees_WithIdsThatAreSlugs_AndNothingLostOrTaken(string company, string department)
    {
        var state = App.EmptyState(TenantOf(company, department));

        state.ReconstitutionsToday.ShouldBe(0);
        state.Employees.Count.ShouldBe(Rosters.Size);
        state.Employees.Select(employee => employee.Id).ShouldBeUnique();
        state.Employees.Select(employee => employee.Name).ShouldBeUnique();
        state.Employees.ShouldAllBe(employee => Slug().IsMatch(employee.Id) && employee.LivesLost == 0 && employee.LeaveDaysTaken == 0);
        state.Employees.ShouldAllBe(employee => !string.IsNullOrWhiteSpace(employee.Name) && !string.IsNullOrWhiteSpace(employee.Role));
    }

    // The empty state is answered to every visitor who did nothing yet, so it is one object that nothing changes.
    [Fact]
    public void TheEmptyState_IsTheSameObject_ForEveryVisitor()
    {
        var first = App.EmptyState(TenantOf("acme", "rocket-skates"));
        var second = App.EmptyState(TenantOf("acme", "rocket-skates"));

        second.ShouldBeSameAs(first);
        first.Employees.Select(employee => employee.Id).ShouldBe(["axel-rate", "otto-brakes", "crash-landon", "cliff-hanger"]);
        (first.Employees is IList<Employee> { IsReadOnly: false }).ShouldBeFalse();
    }

    // The roster goes by the Company and the Department: Globex has no anvil logistics, so it gets the temps.
    [Theory]
    [InlineData("globex", "anvil-logistics")]
    [InlineData("acme", "talent-acquisition")]
    [InlineData("acme", "Rocket-Skates")]
    public void ATenantThatTheSetDoesNotHave_GetsFourTemps(string company, string department)
    {
        var state = App.EmptyState(TenantOf(company, department));

        state.Employees.Select(employee => employee.Id).ShouldBe(["pat-pending", "justin-case", "phil-inn", "tim-porary"]);
        state.Employees.Select(employee => employee.Name).ShouldBe(["Pat Pending", "Justin Case", "Phil Inn", "Tim Porary"]);
    }

    private static Tenant TenantOf(string company, string department)
    {
        return new Tenant { Key = $"exe.{company}.hr.{department}", Company = company, Application = "hr", Department = department };
    }

    [GeneratedRegex(@"^[a-z]+(-[a-z]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Slug();
}
