using _42.Crumble.SourceGenerator.Validation;
using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator;

/// <summary>Finds the types of a crumb that no JSON can carry. Whether it carries all of another type is checked at each call.</summary>
internal static class JsonCheck
{
    private static readonly HashSet<string> Types =
    [
        "System.Type",
        "System.IO.Stream",
        "System.IServiceProvider",
        "System.Text.StringBuilder",
        "System.Collections.Generic.IAsyncEnumerable<T>",
        "System.Threading.CancellationToken",
        "System.Threading.Tasks.Task",
        "System.Threading.Tasks.ValueTask",
        "System.Threading.Tasks.ValueTask<TResult>",
    ];

    /// <summary>Gives one type for the input and one for the output.</summary>
    public static IEnumerable<ITypeSymbol> FindTypesWithoutJson(IMethodSymbol crumb)
    {
        var types = crumb.Parameters.Select(static parameter => parameter.Type);

        if (CrumbValidator.FindOutput(crumb) is { } output)
        {
            types = types.Append(output);
        }

        return types.Select(FindTypeWithoutJson).OfType<ITypeSymbol>();
    }

    private static ITypeSymbol? FindTypeWithoutJson(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol { Rank: > 1 } => type,
        IArrayTypeSymbol array => FindTypeWithoutJson(array.ElementType),
        _ when IsWithoutJson(type) => type,
        INamedTypeSymbol named => named.TypeArguments.Select(FindTypeWithoutJson).FirstOrDefault(static argument => argument is not null),
        _ => null,
    };

    private static bool IsWithoutJson(ITypeSymbol type)
    {
        if (type.TypeKind is TypeKind.Delegate or TypeKind.Pointer or TypeKind.FunctionPointer
            || type.SpecialType is SpecialType.System_IntPtr or SpecialType.System_UIntPtr)
        {
            return true;
        }

        for (var current = type; current is not null; current = current.BaseType)
        {
            if (Types.Contains(current.OriginalDefinition.ToDisplayString()))
            {
                return true;
            }
        }

        return false;
    }
}
