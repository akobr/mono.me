using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// What the catalog of scenarios promises of an application, checked against the running application: for every
// effect that names it, the listed tenants show the baseline values before the step's write, the expected ones after
// it, and the baseline again after the restore, while the tenants listed as unchanged stay as they were. The writes go
// to the stage as the Director sends them to the platform, and the application sees them as it sees the platform: at
// its next read. So an application's test only names its application.
internal static class CatalogEffects
{
    // The ids of the scenarios with an effect on the application, for the data of a theory.
    public static IReadOnlyList<string> ScenariosOf(string app)
    {
        return [.. ScenarioCatalog.Load(new FileSystem()).WithEffectsOn(app).Select(scenario => scenario.Id)];
    }

    // Plays one scenario on the host's stage, which must be at its baseline. Answers what is wrong, one line each;
    // nothing when the application shows what the catalog says. volatilePaths: the paths of settings that move with
    // every read, which a tenant listed as unchanged may differ in.
    public static async Task<IReadOnlyList<string>> CheckAsync(ExhibitionAppHost host, string app, string scenarioId, params string[] volatilePaths)
    {
        ArgumentNullException.ThrowIfNull(host);

        var scenario = ScenarioCatalog.Load(new FileSystem()).Find(scenarioId);
        var effects = scenario.Steps.SelectMany(step => step.Effects).Where(effect => effect.App == app).ToList();
        var problems = new List<string>();

        if (effects.Count == 0)
        {
            return [$"The scenario '{scenarioId}' has no effect on the application '{app}'."];
        }

        var baseline = await host.TenantsAsync();

        foreach (var effect in effects)
        {
            CheckValues(problems, baseline, effect.Tenants, effect.Baseline, "at the baseline");
        }

        foreach (var step in scenario.Steps)
        {
            // A refused step is a write that the platform does not take, so the stage stays as it is.
            if (step.IsAccepted && !ScenarioCatalog.Apply(host.Stage, step.Write, step.Write.Apply))
            {
                problems.Add($"The write of the step '{step.Id}' changed nothing on the stage.");
            }

            host.Advance(ExhibitionAppHost.PastIdle);
            var applied = await host.TenantsAsync();

            foreach (var effect in step.Effects.Where(effect => effect.App == app))
            {
                CheckValues(problems, applied, effect.Tenants, effect.Expect, $"after the step '{step.Id}'");
                CheckUnchanged(problems, baseline, applied, effect.Unchanged, volatilePaths, $"after the step '{step.Id}'");
            }
        }

        foreach (var step in scenario.Steps.Reverse().Where(step => step.Write.Restore is not null))
        {
            ScenarioCatalog.Apply(host.Stage, step.Write, step.Write.Restore!.Value);
        }

        host.Advance(ExhibitionAppHost.PastIdle);
        var restored = await host.TenantsAsync();

        foreach (var effect in effects)
        {
            CheckValues(problems, restored, effect.Tenants, effect.Baseline, "after the restore");
            CheckUnchanged(problems, baseline, restored, effect.Unchanged, volatilePaths, "after the restore");
        }

        return problems;
    }

    private static void CheckValues(
        List<string> problems,
        IReadOnlyList<JsonElement> tenants,
        IReadOnlyList<string> keys,
        IReadOnlyDictionary<string, JsonElement> values,
        string when)
    {
        foreach (var key in keys)
        {
            if (Find(tenants, key) is not { } tenant)
            {
                problems.Add($"The application has no tenant '{key}' {when}.");
                continue;
            }

            foreach (var (path, expected) in values)
            {
                var actual = JsonValues.OfTenant(tenant, path);

                if (actual is not { } value || !JsonValues.AreEqual(value, expected))
                {
                    problems.Add($"{key}: {path} is {JsonValues.Print(actual)} {when}, and the catalog says {JsonValues.Print(expected)}.");
                }
            }
        }
    }

    // The settings and the status of a tenant that a step must not touch are what they were at the baseline.
    private static void CheckUnchanged(
        List<string> problems,
        IReadOnlyList<JsonElement> before,
        IReadOnlyList<JsonElement> after,
        IReadOnlyList<string> keys,
        string[] volatilePaths,
        string when)
    {
        foreach (var key in keys)
        {
            if (Find(before, key) is not { } was || Find(after, key) is not { } now)
            {
                problems.Add($"The application has no tenant '{key}' {when}, and the catalog lists it as unchanged.");
                continue;
            }

            foreach (var path in new[] { "status", "settings" })
            {
                var changed = JsonValues.Differences(JsonValues.At(was, path) ?? default, JsonValues.At(now, path) ?? default, path)
                    .Where(difference => !volatilePaths.Contains(difference.StartsWith("settings.", StringComparison.Ordinal) ? difference["settings.".Length..] : difference))
                    .ToList();

                if (changed.Count > 0)
                {
                    problems.Add($"{key}: {string.Join(", ", changed)} changed {when}, and the catalog lists the tenant as unchanged.");
                }
            }
        }
    }

    private static JsonElement? Find(IReadOnlyList<JsonElement> tenants, string key)
    {
        var tenant = tenants.FirstOrDefault(item => item.GetProperty("key").GetString() == key);
        return tenant.ValueKind == JsonValueKind.Object ? tenant : null;
    }
}
