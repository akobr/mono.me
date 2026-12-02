using System.Text.Json;
using System.Text.Json.Serialization;

namespace _42.Platform.Exhibition.Apps.Shared;

// GET /api/app: the application, its Solution as the platform describes it, where it reads, and how often. Choices
// are the fixed lists that the application publishes for the SPA: absent for an application without any.
internal sealed record AppAnswer(
    string App,
    SolutionInfo Solution,
    StageScope Stage,
    AppAnswer.RefreshView Refresh,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? Choices,
    DateTimeOffset Now)
{
    // The two speeds of the configuration reads in seconds, and which one is on now.
    internal sealed record RefreshView(bool Live, double LiveConfigurationSeconds, double IdleConfigurationSeconds);
}
