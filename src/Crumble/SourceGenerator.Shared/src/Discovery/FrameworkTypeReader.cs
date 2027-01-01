using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Crumble.SourceGenerator.Discovery;

/// <summary>
/// Tells from syntax which types the generated code treats in a special way: tasks and strings. It follows the aliases
/// of the same file. Without a compilation it cannot know the aliases of other files or a type of the user named
/// Task, so <see cref="Validation.CrumbValidator"/> compares every answer with the semantic model.
/// </summary>
internal static class FrameworkTypeReader
{
    private const string GlobalPrefix = "global::";

    /// <param name="result">The type argument of the task, or <c>null</c> for a task without a result.</param>
    public static bool IsTask(TypeSyntax type, out TypeSyntax? result)
    {
        var written = FollowAlias(type);
        var arguments = GetSimpleName(written) is GenericNameSyntax generic
            ? generic.TypeArgumentList.Arguments
            : default;

        result = arguments.FirstOrDefault();
        return arguments.Count < 2
               && (IsNamed(written, "System.Threading.Tasks.Task") || IsNamed(written, "System.Threading.Tasks.ValueTask"));
    }

    public static bool IsString(TypeSyntax type)
    {
        var written = FollowAlias(type is NullableTypeSyntax nullable ? nullable.ElementType : type);

        return written is PredefinedTypeSyntax predefined
            ? predefined.Keyword.IsKind(SyntaxKind.StringKeyword)
            : IsNamed(written, "System.String");
    }

    private static TypeSyntax FollowAlias(TypeSyntax type)
    {
        // this ends, because an alias is not in scope of the using directives next to it
        while (type is IdentifierNameSyntax name && FindAlias(name) is { } target)
        {
            type = target;
        }

        return type;
    }

    private static bool IsNamed(TypeSyntax type, string fullName)
    {
        if (ReadName(type) is not { } name)
        {
            return false;
        }

        // the name can be written without its namespace, or with a part of it
        return name.StartsWith(GlobalPrefix, StringComparison.Ordinal)
            ? name == GlobalPrefix + fullName
            : name == fullName || fullName.EndsWith($".{name}", StringComparison.Ordinal);
    }

    private static string? ReadName(TypeSyntax type)
    {
        return type switch
        {
            QualifiedNameSyntax qualified when ReadName(qualified.Left) is { } left
                => $"{left}.{qualified.Right.Identifier.ValueText}",
            AliasQualifiedNameSyntax { Alias.Identifier.RawKind: (int)SyntaxKind.GlobalKeyword } name
                => GlobalPrefix + name.Name.Identifier.ValueText,
            AliasQualifiedNameSyntax name when FindAlias(name.Alias) is { } target && ReadName(target) is { } left
                => $"{left}.{name.Name.Identifier.ValueText}",
            IdentifierNameSyntax name when FindAlias(name) is { } target
                => ReadName(target),
            SimpleNameSyntax name when !IsNestedType(name)
                => name.Identifier.ValueText,
            _ => null,
        };
    }

    private static SimpleNameSyntax? GetSimpleName(TypeSyntax type)
    {
        return type switch
        {
            QualifiedNameSyntax qualified => qualified.Right,
            AliasQualifiedNameSyntax alias => alias.Name,
            _ => type as SimpleNameSyntax,
        };
    }

    private static TypeSyntax? FindAlias(IdentifierNameSyntax name)
    {
        if (IsNestedType(name))
        {
            return null;
        }

        var own = name.FirstAncestorOrSelf<UsingDirectiveSyntax>()?.Parent;

        return name.Ancestors()
            .Where(scope => scope != own)
            .Select(static scope => scope switch
            {
                BaseNamespaceDeclarationSyntax @namespace => @namespace.Usings,
                CompilationUnitSyntax unit => unit.Usings,
                _ => default,
            })
            .SelectMany(static usings => usings)
            .FirstOrDefault(@using => @using.Alias?.Name.Identifier.ValueText == name.Identifier.ValueText)
            ?.NamespaceOrType;
    }

    /// <summary>A type nested in the crumb class comes before an alias and before a type of a namespace.</summary>
    private static bool IsNestedType(SimpleNameSyntax name)
    {
        return name.Ancestors()
            .OfType<TypeDeclarationSyntax>()
            .SelectMany(static type => type.Members.OfType<BaseTypeDeclarationSyntax>())
            .Any(type => type.Identifier.ValueText == name.Identifier.ValueText);
    }
}
