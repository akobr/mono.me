namespace _42.Platform.Exhibition.Apps.Hr;

// What HR makes of a tenant's configuration. ToonDayHR tracks survival and puts employees back together; HammockHR
// relocates them and has a dress code. The part that a tenant's Application does not have is null, and absent in the
// answer.
public sealed record HrSettings(
    LeaveSettings Leave,
    PayrollSettings Payroll,
    ReviewSettings Reviews,
    OnboardingSettings Onboarding,
    SurvivalSettings? Survival,
    ReconstitutionSettings? Reconstitution,
    RelocationSettings? Relocation,
    DressCodeSettings? DressCode,
    string? RiskProfile,
    int? Seats);
