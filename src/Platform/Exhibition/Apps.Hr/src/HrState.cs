namespace _42.Platform.Exhibition.Apps.Hr;

// What a visitor did in a tenant: the roster with each employee's lost lives and taken leave, and how many employees
// were put back together. "Today" is the visitor's session: the count starts anew with it.
public sealed record HrState(IReadOnlyList<Employee> Employees, int ReconstitutionsToday);
