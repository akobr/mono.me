using System.Text.Json;

namespace _42.Platform.Exhibition.Apps.Shared;

// What the services of an application need to know of it, without its types of settings and state.
internal sealed class ExhibitionAppInfo
{
    private const string SolutionTypeCode = "rst";

    public ExhibitionAppInfo(string name, string solution, Func<Tenant, IReadOnlyList<string>> extraKeys, JsonElement? choices)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(solution);

        Name = name;
        Solution = solution;
        SolutionKey = $"{SolutionTypeCode}.{solution}";
        ExtraKeys = extraKeys;
        Choices = choices;
    }

    // crm
    public string Name { get; }

    // crm
    public string Solution { get; }

    // rst.crm
    public string SolutionKey { get; }

    // The documents that the application reads for a tenant besides the tenant's own, by their annotation keys.
    public Func<Tenant, IReadOnlyList<string>> ExtraKeys { get; }

    // The fixed lists that the application publishes, as GET /api/app answers them. Null for an application without.
    public JsonElement? Choices { get; }
}
