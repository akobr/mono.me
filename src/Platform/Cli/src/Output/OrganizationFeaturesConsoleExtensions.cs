using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Services.Projects;
using _42.Platform.Storyteller.Sdk;

namespace _42.Platform.Cli.Output;

// The type, the plan and the features of an organization in the words of sform. The API decides them and an older one
// doesn't know them, so nothing is said without its answer, nor about a state this version of sform doesn't know.
internal static class OrganizationFeaturesConsoleExtensions
{
    private const string Available = "Available";
    private const string NotOffered = "NotOffered";
    private const string NotInPlan = "NotInPlan";

    // How long the read may hold back a command that has its own result.
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);

    // The features that the credential kinds and the secret levels show by the names the options of sform take.
    private static readonly HashSet<string> ShownAsKindOrLevel = new(StringComparer.Ordinal)
    {
        "ApiKeys", "ClientCredentials", "FederatedMachines", "Certificates", "Hsm", "Byok", "Hyok",
    };

    // The features of the organization of the key; null when they can't be read, whatever goes wrong: an older API answers
    // 404, and the result of the command matters more.
    public static async Task<OrganizationFeatures?> TryGetFeaturesAsync(this IAccessApiClient @this, string pointKey)
    {
        using var timeout = new CancellationTokenSource(ReadTimeout);

        try
        {
            return await @this.GetOrganizationFeaturesAsync(pointKey, timeout.Token);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // The type, the plan, and a line for each feature, credential kind and secret level that isn't available or comes from
    // an add-on. type is what the access point says without the features; nothing is written when neither says anything.
    public static void WriteOrganization(this IExtendedConsole @this, string organization, string? type, OrganizationFeatures? features, DateTimeOffset now)
    {
        var lines = new List<string>();

        if ((features?.Type ?? type) is { Length: > 0 } knownType)
        {
            lines.Add($"  Type: {knownType}");
        }

        if (features is not null)
        {
            if (DescribePlan(features.Plan) is { } plan)
            {
                lines.Add($"  Plan: {plan}");
            }

            lines.AddRange(DescribeFeatures(features, now));
        }

        if (lines.Count < 1)
        {
            return;
        }

        @this.WriteLine();
        @this.WriteHeader("Organization ", organization.ThemedHighlight(@this.Theme));

        foreach (var line in lines)
        {
            @this.WriteLine(line);
        }
    }

    // The enabled kinds of a project that are not in the plan any more, with until when their machines work.
    public static IReadOnlyList<string> DescribeKindsNotInPlan(this OrganizationFeatures? @this, IEnumerable<string> enabledKinds, DateTimeOffset now)
    {
        var enabled = enabledKinds.ToHashSet(StringComparer.Ordinal);

        return [.. (@this?.MachineCredentialKinds ?? [])
            .Where(kind => kind.State == NotInPlan && enabled.Contains(kind.Name))
            .Select(kind => $"{kind.Name} ({DescribeExistingMachines(kind, now)})")];
    }

    private static string? DescribePlan(OrganizationPlanState? plan)
    {
        var name = string.IsNullOrWhiteSpace(plan?.Title) ? plan?.Name : plan.Title;

        return plan?.State switch
        {
            "Current" when !string.IsNullOrWhiteSpace(name) => name + Until(plan.ExpiresAt),
            "LastKnown" when !string.IsNullOrWhiteSpace(name) => $"{name}{Until(plan.ExpiresAt)} (the last known plan, the current one can't be read now)",
            "LastKnown" or "Unknown" => "can't be read now; anything new follows the free plan, and what exists goes on",
            _ => null,
        };
    }

    private static List<string> DescribeFeatures(OrganizationFeatures features, DateTimeOffset now)
    {
        // The part of the line that names it, its state, and what goes on without it in the plan.
        var all = (features.MachineCredentialKinds ?? [])
            .Select(kind => (Label: $"Machine kind {kind.Name}", State: kind, Existing: "; " + DescribeExistingMachines(kind, now)))
            .Concat((features.SecretProtections ?? [])
                .Select(level => (Label: $"Secret level {level.Name}", State: level, Existing: "; existing secrets go on")))
            .Concat((features.Features ?? [])
                .Where(feature => !ShownAsKindOrLevel.Contains(feature.Name))
                .Select(feature => (Label: LabelOf(feature.Name), State: feature, Existing: string.Empty)))
            .ToList();

        var missing = all
            .Where(item => item.State.State is NotOffered or NotInPlan)
            .Select(item => item.State.State == NotOffered
                ? $"   - {item.Label}: not offered by this deployment"
                : $"   - {item.Label}: not in the plan{(item.State.IsAddOn ? ", but an add-on can include it" : string.Empty)}{item.Existing}")
            .ToList();
        var added = all
            .Where(item => item.State is { State: Available, IsAddOn: true })
            .Select(item => $"   - {item.Label}{Until(item.State.ExpiresAt)}")
            .ToList();
        var lines = new List<string>();

        if (missing.Count > 0)
        {
            lines.Add("  Not available:");
            lines.AddRange(missing);
        }
        else if (all.Count > 0 && all.TrueForAll(item => item.State.State == Available))
        {
            lines.Add("  Features: all available");
        }

        if (added.Count > 0)
        {
            lines.Add("  From an add-on:");
            lines.AddRange(added);
        }

        return lines;
    }

    // Without a date nobody knows when the feature ended, and the machines go on.
    private static string DescribeExistingMachines(FeatureState kind, DateTimeOffset now)
    {
        return kind.WorksUntil is { } worksUntil
            ? $"existing machines {(worksUntil > now ? "work" : "worked")} until {Format(worksUntil)}"
            : "existing machines go on";
    }

    // The features without a credential kind or a secret level.
    private static string LabelOf(string feature)
    {
        return feature switch
        {
            "ExternalStores" => "External stores",
            "Sso" => "Single sign-on",
            _ => feature,
        };
    }

    private static string Until(DateTimeOffset? time)
    {
        return time is null ? string.Empty : $", until {Format(time.Value)}";
    }

    // Local time, as every date of the account commands.
    private static string Format(DateTimeOffset time)
    {
        return ProjectDisplay.BuiltIn.FormatDateTime(time);
    }
}
