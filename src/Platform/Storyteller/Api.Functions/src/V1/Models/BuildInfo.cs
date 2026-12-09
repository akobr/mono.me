namespace _42.Platform.Storyteller.Api.V1.Models;

// The build of the running API (GET v1/health/build): which commit runs, so a deployment can check it. Nothing of a tenant.
public record class BuildInfo
{
    // The full commit, 40 lower-case hex characters.
    public required string Commit { get; init; }

    // When the package was built, from its build.json; absent without one.
    public DateTimeOffset? BuiltAt { get; init; }

    // The Sentry release of the build, only while errors are reported to Sentry.
    public string? Release { get; init; }
}
