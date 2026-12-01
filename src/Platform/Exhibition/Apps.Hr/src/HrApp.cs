using System.Globalization;

using _42.Platform.Exhibition.Apps.Shared;

namespace _42.Platform.Exhibition.Apps.Hr;

// The HR of Fourth Wall Software: ToonDayHR for Acme Corp and HammockHR for Globex, one tenant per AppUsage of rst.hr.
// A tenant has a roster of four. ToonDayHR counts the lives they lose, as its configuration says; both Applications
// approve leave against the total of the tenant's configuration.
public sealed class HrApp : ExhibitionApp<HrSettings, HrState>
{
    public const string IncidentsAction = "incidents";
    public const string LeaveRequestsAction = "leave-requests";

    // The days of one leave request.
    public const int MinLeaveDays = 1;
    public const int MaxLeaveDays = 60;

    // What an action takes, said to a caller who sent something else.
    public const string IncidentInput = "An incident takes an employee: the id of one of state.employees of this tenant.";
    public const string LeaveInput = "A leave request takes an employee, the id of one of state.employees of this tenant, and days from 1 to 60.";

    // Why the configuration says no to an incident.
    public const string NoSurvivalTracking = "Nobody counts lives here. Everybody is expected to make do with one.";
    public const string SurvivalSwitchedOff = "Survival tracking is switched off here. Incidents still happen; nobody writes them down.";
    public const string OutOfLives = "This employee is out of lives. Please stop dropping things on them.";
    public const string ReconstitutionLimitReached = "The reconstitution desk has reached its limit for today. Please stay in one piece until tomorrow.";

    // And to a leave request.
    public const string NoLeaveTotal = "The configuration of this tenant sets no total of leave, so nothing can be approved.";

    public const string LeaveApproved = "Approved. The calendar has been warned.";

    public override string Name => "hr";

    // The green of Fourth Wall Software's own HR, for a Company without a brand color.
    public override string DefaultBrandColor => "#2E8B57";

    // The roster of the tenant: everybody in one piece, nobody on leave.
    public override HrState EmptyState(Tenant tenant)
    {
        return Rosters.Of(tenant);
    }

    public override HrSettings ReadSettings(Tenant tenant, ConfigurationReader configuration)
    {
        // Only ToonDayHR tracks survival and puts employees back together.
        var survival = configuration.Has("hr.survivalTracking")
            ? new SurvivalSettings(
                configuration.Bool("hr.survivalTracking.enabled"),
                configuration.Int("hr.survivalTracking.livesPerEmployee"),
                configuration.String("hr.survivalTracking.resetCycle"),
                configuration.Int("hr.survivalTracking.alertAfterLosses"),
                configuration.String("hr.survivalTracking.alertChannel"))
            : null;
        var reconstitution = configuration.Has("hr.reconstitution")
            ? new ReconstitutionSettings(
                configuration.Strings("hr.reconstitution.methods", []),
                configuration.Int("hr.reconstitution.maxPerDay"),
                configuration.String("hr.reconstitution.requiresForm"))
            : null;

        // Only HammockHR relocates its employees and tells them what to wear.
        var relocation = configuration.Has("hr.relocation")
            ? new RelocationSettings(
                configuration.String("hr.relocation.package"),
                configuration.Strings("hr.relocation.includes", []),
                configuration.Int("hr.relocation.quarterlyTarget"))
            : null;
        var dressCode = configuration.Has("hr.dressCode")
            ? new DressCodeSettings(
                configuration.String("hr.dressCode.default"),
                configuration.String("hr.dressCode.neckties"),
                configuration.String("hr.dressCode.shoes"))
            : null;

        return new HrSettings(
            new LeaveSettings(
                configuration.Int("hr.leave.baseDays"),
                configuration.Int("hr.leave.bonusDays"),
                configuration.Int("hr.leave.totalDays"),
                configuration.Bool("hr.leave.carryOver")),
            new PayrollSettings(
                configuration.String("hr.payroll.cycle"),
                configuration.Int("hr.payroll.payday"),
                configuration.String("hr.payroll.currency"),
                configuration.String("hr.payroll.bonusDelivery")),
            new ReviewSettings(configuration.String("hr.reviews.frequency")),
            new OnboardingSettings(
                configuration.Strings("hr.onboarding.checklist", []),
                configuration.Number("hr.onboarding.durationDays")),
            survival,
            reconstitution,
            relocation,
            dressCode,
            configuration.String("appUsage.riskProfile"),
            configuration.Int("appUsage.seats"));
    }

    public override void MapActions(ActionMap<HrSettings, HrState> actions)
    {
        actions.Map<IncidentRequest>(IncidentsAction, ReportIncident);
        actions.Map<LeaveRequest>(LeaveRequestsAction, RequestLeave);
    }

    // Why a leave request is beyond the total: the days that are left. The numbers are the tenant's and the
    // session's, never the request's.
    internal static string NotEnoughLeave(int left, int total)
    {
        return string.Create(CultureInfo.InvariantCulture, $"That is more leave than is left: {left} of {total} days.");
    }

    // An employee loses a life and is put back together. How many lives there are, when the Department's channel
    // hears of it and how the employee is reconstituted is the tenant's configuration at this moment; the state only
    // counts what happened. So a change of the configuration shows at the next incident, and in the hearts at once.
    private static ActionOutcome<HrState> ReportIncident(ActionContext<HrSettings, HrState> context, IncidentRequest request)
    {
        // The employee of the roster, not the text that came: nothing a visitor sends is kept or answered.
        if (Find(context.State, request.Employee) is not { } employee)
        {
            return context.Invalid(IncidentInput);
        }

        if (context.Settings.Survival is not { } survival)
        {
            return context.Refused(NoSurvivalTracking);
        }

        if (survival.Enabled != true)
        {
            return context.Refused(SurvivalSwitchedOff);
        }

        // A configuration that names no number of lives gives none.
        var lives = Math.Max(survival.LivesPerEmployee ?? 0, 0);

        if (employee.LivesLost >= lives)
        {
            return context.Refused(OutOfLives);
        }

        var reconstitution = context.Settings.Reconstitution;

        if (reconstitution?.MaxPerDay is { } maxPerDay && context.State.ReconstitutionsToday >= maxPerDay)
        {
            return context.Refused(ReconstitutionLimitReached);
        }

        var lost = employee.LivesLost + 1;
        var alert = survival.AlertAfterLosses is { } losses && lost >= losses;
        var method = Reconstitutions.Pick(reconstitution?.Methods, context.State.ReconstitutionsToday);

        return context.Done(
            new IncidentResult(
                employee.Id,
                employee.Name,
                lost,
                lives - lost,
                alert,
                alert ? survival.AlertChannel : null,
                method,
                reconstitution?.RequiresForm,
                Reconstitutions.Describe(method)),
            new HrState(Replace(context.State.Employees, employee with { LivesLost = lost }), context.State.ReconstitutionsToday + 1));
    }

    // Leave is approved while the employee's days stay within the total of the tenant's configuration. The total is
    // read at every request, so more leave on the Solution approves what was refused a moment ago.
    private static ActionOutcome<HrState> RequestLeave(ActionContext<HrSettings, HrState> context, LeaveRequest request)
    {
        if (Find(context.State, request.Employee) is not { } employee || request.Days is not { } days || days < MinLeaveDays || days > MaxLeaveDays)
        {
            return context.Invalid(LeaveInput);
        }

        if (context.Settings.Leave.TotalDays is not { } configured)
        {
            return context.Refused(NoLeaveTotal);
        }

        var total = Math.Max(configured, 0);

        // Never below zero: a total that shrinks under what is taken leaves nothing, and takes nothing back.
        var left = Math.Max(total - employee.LeaveDaysTaken, 0);

        if (days > left)
        {
            return context.Refused(NotEnoughLeave(left, total));
        }

        var taken = employee.LeaveDaysTaken + days;

        return context.Done(
            new LeaveResult(employee.Id, employee.Name, days, taken, total - taken, total, LeaveApproved),
            context.State with { Employees = Replace(context.State.Employees, employee with { LeaveDaysTaken = taken }) });
    }

    // By the exact id of the roster. Null for a text that is no such id, and for none.
    private static Employee? Find(HrState state, string? id)
    {
        return id is null ? null : state.Employees.FirstOrDefault(employee => string.Equals(employee.Id, id, StringComparison.Ordinal));
    }

    // The roster with one employee changed, in its order.
    private static IReadOnlyList<Employee> Replace(IReadOnlyList<Employee> employees, Employee changed)
    {
        return [.. employees.Select(employee => string.Equals(employee.Id, changed.Id, StringComparison.Ordinal) ? changed : employee)];
    }
}
