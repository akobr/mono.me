using System.Collections.Frozen;

using _42.Platform.Storyteller.Api.ErrorReporting;

namespace _42.Platform.Storyteller.Api.Security;

// The names in a route (424-241). The handlers read and write the organization, project and view of their route as they
// are, and the storage accepts any of them, so a name that is not one (a dot, the separator of every key, upper case) would
// reach data no access point covers: a machine of acme/app on the route acme.app/x passed as acme/app and wrote into the
// organization "acme.app". Organization and project follow the name rules (NameRules.IsValidName, the pattern without the
// reserved words). A view is one segment of a key, so a legacy view that breaks the rules (Prod) stays reachable, but a dot
// never passes. RouteNameMiddleware checks every function before any credential or storage is read; the access checks
// check organization and project again where they use them.
public static class RouteNames
{
    public const string Organization = Definitions.Parameters.Organization;
    public const string Project = Definitions.Parameters.Project;
    public const string View = Definitions.Parameters.View;
    public const string ViewTo = Definitions.Parameters.ViewTo;

    // Longest legacy view a route may name: the bound of the segments of the federated token exchange.
    public const int MaxViewLength = 128;

    // The functions whose routes are not checked here: the anonymous token endpoint of federated machines answers every
    // refusal as an OAuth invalid_request and checks its segments itself (FederatedTokenExchangeService).
    internal static readonly FrozenSet<string> Exempt = FrozenSet.ToFrozenSet(
        [nameof(V1.FederationHttp.PostMachineToken)],
        StringComparer.Ordinal);

    private static readonly string[] NameParameters = [Organization, Project, View, ViewTo];

    private static readonly Lazy<FrozenDictionary<string, string[]>> Functions = new(Read);

    // The name parameters of the function's route, in the order of the route; empty for a function without a route, one of
    // another assembly (the OpenAPI extension's) and an exempt one.
    public static IReadOnlyList<string> Of(string functionName)
    {
        return Functions.Value.TryGetValue(functionName, out var parameters) ? parameters : [];
    }

    public static bool IsValid(string parameter, string? value)
    {
        return parameter switch
        {
            Organization or Project => NameRules.IsValidName(value),
            View or ViewTo => IsViewSegment(value),
            _ => throw new ArgumentOutOfRangeException(nameof(parameter), parameter, "Not a name parameter of a route."),
        };
    }

    // A view in a route: one segment of a key. New views follow the name rules where they are registered (IViewService).
    public static bool IsViewSegment(string? value)
    {
        return !string.IsNullOrEmpty(value)
            && value.Length <= MaxViewLength
            && !value.Any(character => character is '.' or '/' or '\\' or '?' or '#' || char.IsWhiteSpace(character) || char.IsControl(character));
    }

    // The source is where the message says the name comes from: the route, or a body that names its target.
    public static void Ensure(string parameter, string? value, string source = "route")
    {
        if (!IsValid(parameter, value))
        {
            throw new InvalidInputException(Describe(parameter, value, source), ErrorCodes.InvalidName);
        }
    }

    public static void EnsureOrganization(string? organization)
    {
        Ensure(Organization, organization);
    }

    public static void EnsureOrganizationAndProject(string? organization, string? project, string source = "route")
    {
        Ensure(Organization, organization, source);
        Ensure(Project, project, source);
    }

    private static string Describe(string parameter, string? value, string source)
    {
        var shown = value is null ? "nothing" : $"'{(value.Length > 70 ? $"{value[..70]}…" : value)}'";
        return parameter is View or ViewTo
            ? $"The {source} names the view {shown}, which is not a view name: use 1 to {MaxViewLength} characters without a dot, a slash, a backslash, '?', '#', white space or control characters."
            : $"The {source} names the {parameter} {shown}, which is not a valid {parameter} name: use 2 to 63 lower-case letters, digits or hyphens, starting with a letter or a digit.";
    }

    private static FrozenDictionary<string, string[]> Read()
    {
        var functions = new Dictionary<string, string[]>(StringComparer.Ordinal);

        foreach (var (name, trigger) in FunctionTransactionNames.All)
        {
            if (trigger.Template is null || Exempt.Contains(name))
            {
                continue;
            }

            var segments = trigger.Template.Split('/');
            var parameters = NameParameters
                .Where(parameter => segments.Contains($"{{{parameter}}}", StringComparer.Ordinal))
                .OrderBy(parameter => Array.IndexOf(segments, $"{{{parameter}}}"))
                .ToArray();

            if (parameters.Length > 0)
            {
                functions[name] = parameters;
            }
        }

        return functions.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
