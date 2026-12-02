namespace _42.Platform.Exhibition.Apps.Hr;

// hr.onboarding. The duration is no whole number everywhere: HammockHR is done in half a day.
public sealed record OnboardingSettings(IReadOnlyList<string> Checklist, double? DurationDays);
