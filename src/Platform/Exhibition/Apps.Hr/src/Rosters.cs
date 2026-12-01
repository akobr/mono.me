using System.Collections.Frozen;

using _42.Platform.Exhibition.Apps.Shared;

namespace _42.Platform.Exhibition.Apps.Hr;

// The employees of each tenant: four per Department, with names that fit its trade. They are fixed here and are no
// configuration: an action names an employee by the id, and a visitor never types a name. A tenant that the data set
// does not have yet gets four temps.
internal static class Rosters
{
    public const int Size = 4;

    private static readonly HrState Temps = Roster(
        Hire("pat-pending", "Pat Pending", "New Hire"),
        Hire("justin-case", "Justin Case", "Understudy"),
        Hire("phil-inn", "Phil Inn", "Stand-In"),
        Hire("tim-porary", "Tim Porary", "Temp"));

    // By the Company and the Department of a tenant, the second and the fourth name of its key.
    private static readonly FrozenDictionary<string, HrState> ByDepartment = new Dictionary<string, HrState>(StringComparer.Ordinal)
    {
        // Acme Corp, where heavy objects wait in mid-air until somebody looks down.
        [KeyOf("acme", "anvil-logistics")] = Roster(
            Hire("ann-vill", "Ann Vill", "Senior Anvil Rigger"),
            Hire("luke-downe", "Luke Downe", "Ledge Inspector"),
            Hire("miles-below", "Miles Below", "Canyon Floor Surveyor"),
            Hire("hugo-first", "Hugo First", "Drop Zone Volunteer")),

        // The test track ends at a cliff by design.
        [KeyOf("acme", "rocket-skates")] = Roster(
            Hire("axel-rate", "Axel Rate", "Test Pilot"),
            Hire("otto-brakes", "Otto Brakes", "Brake Researcher"),
            Hire("crash-landon", "Crash Landon", "Landing Analyst"),
            Hire("cliff-hanger", "Cliff Hanger", "Test Track Marshal")),

        // Painted tunnels are solid for everybody but roadrunners and trains.
        [KeyOf("acme", "tunnel-painting")] = Roster(
            Hire("matt-finish", "Matt Finish", "Tunnel Painter"),
            Hire("perry-spective", "Perry Spective", "Vanishing Point Specialist"),
            Hire("dee-tour", "Dee Tour", "Road Sign Painter"),
            Hire("walter-wall", "Walter Wall", "Impact Tester")),

        // Globex, where the moving truck is parked outside before the offer is made.
        [KeyOf("globex", "talent-acquisition")] = Roster(
            Hire("rhea-locate", "Rhea Locate", "Relocation Concierge"),
            Hire("dot-edline", "Dot Edline", "Aggressively Friendly Recruiter"),
            Hire("van-parker", "Van Parker", "Moving Truck Coordinator"),
            Hire("sy-esta", "Sy Esta", "Hammock Fitter")),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    // The state of a visitor who did nothing yet in the tenant: everybody in one piece, nobody on leave. The same
    // object for every such visitor, and nothing changes it.
    public static HrState Of(Tenant tenant)
    {
        return ByDepartment.GetValueOrDefault(KeyOf(tenant.Company, tenant.Department), Temps);
    }

    private static string KeyOf(string company, string department)
    {
        return $"{company}.{department}";
    }

    private static Employee Hire(string id, string name, string role)
    {
        return new Employee(id, name, role, 0, 0);
    }

    private static HrState Roster(params Employee[] employees)
    {
        if (employees.Length != Size || employees.DistinctBy(employee => employee.Id, StringComparer.Ordinal).Count() != Size)
        {
            throw new ArgumentException($"A roster has {Size} employees with different ids.", nameof(employees));
        }

        return new HrState(Array.AsReadOnly(employees), 0);
    }
}
