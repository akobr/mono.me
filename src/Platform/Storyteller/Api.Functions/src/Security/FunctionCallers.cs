using System.Collections.Frozen;
using System.Reflection;

using Microsoft.Azure.Functions.Worker.Extensions.OpenApi;

namespace _42.Platform.Storyteller.Api.Security;

// Who may call a function, read once from the marks of the [Function] methods: [MachineAllowed] or [UserOnly]. A function
// without a mark, and a name that is no function of the API, are closed to machines. A test requires exactly one mark on
// every HTTP function.
internal static class FunctionCallers
{
    // The HTTP functions of the OpenAPI extension, whose assembly cannot carry the marks: they give everybody the same
    // public document and its UI, so a client that sends machine credentials gets them too.
    public static readonly FrozenSet<string> OfOpenApiExtension = FrozenSet.ToFrozenSet(
    [
        nameof(DefaultOpenApiHttpTrigger.RenderSwaggerDocument),
        nameof(DefaultOpenApiHttpTrigger.RenderOpenApiDocument),
        nameof(DefaultOpenApiHttpTrigger.RenderSwaggerUI),
        nameof(DefaultOpenApiHttpTrigger.RenderOAuth2Redirect),
    ],
    StringComparer.Ordinal);

    private static readonly FrozenSet<string> ForMachines = ApiFunctions.All
        .Where(function => AdmitsMachines(function.Value))
        .Select(function => function.Key)
        .Concat(OfOpenApiExtension)
        .ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> MachineRefusals = ApiFunctions.All
        .Select(function => (function.Key, Mark: function.Value.GetCustomAttribute<UserOnlyAttribute>()))
        .Where(function => function.Mark is not null)
        .ToFrozenDictionary(function => function.Key, function => function.Mark!.MachineMessage, StringComparer.Ordinal);

    public static bool MayMachineCall(string functionName)
    {
        return ForMachines.Contains(functionName);
    }

    // What a machine is told that calls a function it may not.
    public static string MachineRefusalOf(string functionName)
    {
        return MachineRefusals.GetValueOrDefault(functionName, UserOnlyAttribute.DefaultMachineMessage);
    }

    // With both marks the function is closed.
    internal static bool AdmitsMachines(MethodInfo method)
    {
        return method.IsDefined(typeof(MachineAllowedAttribute)) && !method.IsDefined(typeof(UserOnlyAttribute));
    }
}
