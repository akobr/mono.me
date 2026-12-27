using System.Collections.Frozen;
using System.Reflection;

using Microsoft.Azure.Functions.Worker;

namespace _42.Platform.Storyteller.Api;

// The functions of the API by name: every [Function] method of this assembly, the way the worker finds them. The
// functions of other assemblies (the OpenAPI extension's) are not among them. Read once.
internal static class ApiFunctions
{
    private static readonly Lazy<FrozenDictionary<string, MethodInfo>> Methods = new(Read);

    public static IReadOnlyDictionary<string, MethodInfo> All => Methods.Value;

    private static FrozenDictionary<string, MethodInfo> Read()
    {
        return typeof(ApiFunctions).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Select(method => (Method: method, method.GetCustomAttribute<FunctionAttribute>()?.Name))
            .Where(function => function.Name is not null)
            .ToFrozenDictionary(function => function.Name!, function => function.Method, StringComparer.Ordinal);
    }
}
