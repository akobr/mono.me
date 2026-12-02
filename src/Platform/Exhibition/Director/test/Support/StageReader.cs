using System.Globalization;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Director.UnitTests.Support;

// Reads from the stage in memory what an application would show for a tenant: the value at a path of the settings,
// as the effects of the catalog name them. The applications own the real mapping; this one covers the paths that the
// catalog uses, from the tables of the spec (sections 3.3 to 3.6).
internal static class StageReader
{
    // The path of the tenant's status, which is the annotation's and not a value of its configuration.
    public const string StatusPath = "status";

    private const string JobInstance = "uxe.acme.cad.anvil-logistics.gravity-suspension-worker";
    private const string JobPrefix = "job.";

    private static readonly Dictionary<string, string> DocumentPaths = new(StringComparer.Ordinal)
    {
        ["branding.primaryColor"] = "branding.primaryColor",
        ["tickets.prefix"] = "crm.tickets.prefix",
        ["tickets.numberFormat"] = "crm.tickets.numberFormat",
        ["tickets.priority"] = "crm.routing.priority",
        ["physics.gravityDelayMs"] = "physics.gravityDelayMs",
        ["simulation.gravity"] = "cad.simulation.gravity",
        ["survival.livesPerEmployee"] = "hr.survivalTracking.livesPerEmployee",
        ["leave.baseDays"] = "hr.leave.baseDays",
        ["leave.totalDays"] = "hr.leave.totalDays",
        ["countdown.title"] = "social.countdown.title",
        ["gifs.quotaPerDay"] = "appUsage.teamBuilding.gifQuotaPerDay",
    };

    // The value of the setting as a text that compares: a number by its value (27.0 is 27), a text as it is.
    public static async Task<string?> ReadAsync(ExhibitStage stage, string tenant, string settingsPath, DateTimeOffset now)
    {
        if (settingsPath == StatusPath)
        {
            return stage.GetStatus(tenant, now).ToString();
        }

        // LooneyCAD shows its JobInstance as settings.job
        if (settingsPath.StartsWith(JobPrefix, StringComparison.Ordinal))
        {
            return Normalize((await stage.ResolveAsync(JobInstance, now)).SelectToken(settingsPath));
        }

        if (!DocumentPaths.TryGetValue(settingsPath, out var documentPath))
        {
            throw new InvalidOperationException($"The test knows no document path for the settings path '{settingsPath}'. Add it to {nameof(StageReader)}.");
        }

        return Normalize((await stage.ResolveAsync(tenant, now)).SelectToken(documentPath));
    }

    // The value of an effect of the catalog in the same form.
    public static string? Normalize(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetDecimal().ToString("G29", CultureInfo.InvariantCulture),
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Null => null,
            _ => value.GetRawText(),
        };
    }

    private static string? Normalize(JToken? token)
    {
        return token switch
        {
            null or { Type: JTokenType.Null } => null,
            { Type: JTokenType.Integer or JTokenType.Float } => token.Value<decimal>().ToString("G29", CultureInfo.InvariantCulture),
            { Type: JTokenType.String } => token.Value<string>(),
            _ => token.ToString(Newtonsoft.Json.Formatting.None),
        };
    }
}
