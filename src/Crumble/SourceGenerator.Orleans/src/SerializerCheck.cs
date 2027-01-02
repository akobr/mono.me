using _42.Crumble.SourceGenerator.Validation;
using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator;

/// <summary>Finds the types of a crumb that Orleans cannot send to its grain.</summary>
internal static class SerializerCheck
{
    /// <summary>Gives one type for the input and one for the output, when they need <c>[GenerateSerializer]</c> and do not have it.</summary>
    public static IEnumerable<ITypeSymbol> FindTypesWithoutSerializer(IMethodSymbol crumb)
    {
        return EnumerateTypes(crumb).Select(FindTypeWithoutSerializer).OfType<ITypeSymbol>();
    }

    private static IEnumerable<ITypeSymbol> EnumerateTypes(IMethodSymbol method)
    {
        foreach (var parameter in method.Parameters)
        {
            yield return parameter.Type;
        }

        if (CrumbValidator.FindOutput(method) is { } output)
        {
            yield return output;
        }
    }

    private static ITypeSymbol? FindTypeWithoutSerializer(ITypeSymbol type)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                return FindTypeWithoutSerializer(array.ElementType);

            case INamedTypeSymbol named:
                foreach (var argument in named.TypeArguments)
                {
                    if (FindTypeWithoutSerializer(argument) is { } missing)
                    {
                        return missing;
                    }
                }

                // Orleans writes an enum as its number, without the attribute
                if (named.SpecialType != SpecialType.None || named.TypeKind == TypeKind.Enum || named.IsTupleType || IsFrameworkType(named) || CrumbValidator.IsMessageModel(named))
                {
                    return null;
                }

                return named.GetAttributes().Any(static attribute => attribute.AttributeClass?.ToDisplayString() == "Orleans.GenerateSerializerAttribute")
                    ? null
                    : named;

            default:
                return null;
        }
    }

    /// <summary>Orleans has codecs for much of the framework. They cannot be listed here, so these are left to the runtime.</summary>
    private static bool IsFrameworkType(INamedTypeSymbol type)
    {
        var root = type.ContainingNamespace;

        while (root is { ContainingNamespace.IsGlobalNamespace: false })
        {
            root = root.ContainingNamespace;
        }

        return root?.Name is "System" or "Microsoft" or "Orleans";
    }
}
