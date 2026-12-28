using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using _42.Monorepo.Cli.Triggers.Planning;

namespace _42.Monorepo.Cli.Triggers.Output;

/// <summary>
/// The plan as a JSON file, for the jobs of a workflow and for tools.
/// </summary>
internal static class TriggerPlanSerializer
{
    /// <summary>
    /// Gets the format of a plan.
    /// </summary>
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        WriteIndented = true,

        // The file is read as JSON and never put into HTML, so 'feat: a+b' can stay readable.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        RespectNullableAnnotations = true,
    };

    public static string Serialize(TriggerPlan plan)
    {
        return JsonSerializer.Serialize(plan, Options);
    }

    /// <exception cref="TriggerException">The text is no plan of this version of the tool.</exception>
    public static TriggerPlan Deserialize(string json)
    {
        TriggerPlan? plan;

        try
        {
            plan = JsonSerializer.Deserialize<TriggerPlan>(json, Options);
        }
        catch (JsonException exception)
        {
            throw new TriggerException($"The plan cannot be read: {exception.Message}");
        }

        // The serializer does not check the entries of a list.
        if (plan is not null && plan.Stages.Values.Any(events => events is null || events.Contains(null!)))
        {
            throw new TriggerException("The plan cannot be read: a stage has no list of events.");
        }

        return plan?.Schema switch
        {
            TriggerPlan.CURRENT_SCHEMA => plan,
            null => throw new TriggerException("The plan is empty."),
            _ => throw new TriggerException($"The plan has the schema {plan.Schema}, and this version of the tool reads only {TriggerPlan.CURRENT_SCHEMA}. Use the same version to plan and to run."),
        };
    }
}
