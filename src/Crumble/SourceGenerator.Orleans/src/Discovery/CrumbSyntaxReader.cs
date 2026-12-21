using System.Collections.Immutable;
using System.Text;
using _42.Crumble.SourceGenerator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Crumble.SourceGenerator.Discovery;

/// <summary>
/// Finds crumbs in a source file. It runs in the pre-compilation phase, which has no compilation, so everything comes
/// from syntax: types are kept as written and resolved by copying the using directives of the file.
/// A crumb it cannot generate is skipped, and <see cref="Validation.CrumbValidator"/> explains why.
/// </summary>
internal static class CrumbSyntaxReader
{
    private const string CrumbMarker = "Crumb";

    /// <summary>What the reader and the validator agree on to tell a crumb apart, as a string both can build.</summary>
    public static string CreateIdentity(string classFullName, string method, int parameterCount)
    {
        return $"{classFullName}.{method}/{parameterCount}";
    }

    public static CrumbFileModel? Read(AdditionalText file, CSharpParseOptions options, CancellationToken token)
    {
        var text = file.GetText(token);

        if (text is null || text.ToString().IndexOf(CrumbMarker, StringComparison.Ordinal) < 0)
        {
            return null;
        }

        return Read(CSharpSyntaxTree.ParseText(text, options, file.Path, token), token);
    }

    public static CrumbFileModel? Read(SyntaxTree tree, CancellationToken token)
    {
        var root = (CompilationUnitSyntax)tree.GetRoot(token);
        var classes = ImmutableArray.CreateBuilder<CrumbClassModel>();

        foreach (var declaration in root
                     .DescendantNodes(static node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
                     .OfType<TypeDeclarationSyntax>())
        {
            token.ThrowIfCancellationRequested();

            if (IsSupportedClass(declaration) && ReadClass(declaration) is { } model)
            {
                classes.Add(model);
            }
        }

        if (classes.Count < 1)
        {
            return null;
        }

        var usings = string.Join(
            "\n",
            root.Externs.Select(static external => external.ToString())
                .Concat(root.Usings
                    .Where(static @using => @using.GlobalKeyword.IsKind(SyntaxKind.None))
                    .Select(static @using => @using.ToString())));

        return new CrumbFileModel(
            CreateHintName(classes),
            usings,
            new EquatableArray<CrumbClassModel>(classes.ToImmutable()));
    }

    private static string CreateHintName(IReadOnlyList<CrumbClassModel> classes)
    {
        // not from the file path, which differs between machines and would end up in deterministic builds
        var content = string.Join(";", classes.SelectMany(static @class => @class.Crumbs).Select(static crumb => $"{crumb.Identity}:{crumb.Key}:{crumb.InputType}"));
        var hash = MurmurHash3.Hash32(Encoding.UTF8.GetBytes(content));
        return $"Crumbs.{classes[0].FullName}.{hash:x8}.g.cs";
    }

    private static bool IsSupportedClass(TypeDeclarationSyntax declaration)
    {
        if (declaration is not ClassDeclarationSyntax and not RecordDeclarationSyntax { ClassOrStructKeyword.RawKind: not (int)SyntaxKind.StructKeyword })
        {
            return false;
        }

        if (declaration.TypeParameterList is not null
            || HasModifier(declaration.Modifiers, SyntaxKind.AbstractKeyword)
            || HasModifier(declaration.Modifiers, SyntaxKind.StaticKeyword)
            || HasModifier(declaration.Modifiers, SyntaxKind.InternalKeyword))
        {
            return false;
        }

        // an accessibility can be written on another part of a partial class
        return HasModifier(declaration.Modifiers, SyntaxKind.PublicKeyword)
               || HasModifier(declaration.Modifiers, SyntaxKind.PartialKeyword);
    }

    private static CrumbClassModel? ReadClass(TypeDeclarationSyntax declaration)
    {
        var methods = declaration.Members
            .OfType<MethodDeclarationSyntax>()
            .Where(static method => FindAttribute(method, "Crumb") is not null && IsSupportedMethod(method))
            .ToArray();

        if (methods.Length < 1)
        {
            return null;
        }

        var scopes = declaration.Ancestors()
            .OfType<BaseNamespaceDeclarationSyntax>()
            .Reverse()
            .Select(static scope => new NamespaceScopeModel(
                scope.Name.ToString(),
                string.Join("\n", scope.Externs.Select(static external => external.ToString()).Concat(scope.Usings.Select(static @using => @using.ToString())))))
            .ToImmutableArray();

        var @namespace = string.Join(".", scopes.Select(static scope => scope.Name));
        var className = declaration.Identifier.Text;
        var fullName = string.IsNullOrEmpty(@namespace) ? className : $"{@namespace}.{className}";
        var qualifier = CreateQualifier(declaration);
        var overloaded = new HashSet<string>(
            methods.GroupBy(static method => method.Identifier.Text).Where(static group => group.Count() > 1).Select(static group => group.Key),
            StringComparer.Ordinal);

        var crumbs = methods
            .Select(method => ReadCrumb(method, className, fullName, qualifier, overloaded))
            .ToImmutableArray();

        return new CrumbClassModel(
            @namespace,
            new EquatableArray<NamespaceScopeModel>(scopes),
            className,
            new EquatableArray<CrumbModel>(crumbs));
    }

    private static NestedTypeQualifier? CreateQualifier(TypeDeclarationSyntax declaration)
    {
        var nestedTypes = declaration.Members
            .OfType<BaseTypeDeclarationSyntax>()
            .Select(static type => type.Identifier.Text)
            .ToArray();

        return nestedTypes.Length > 0
            ? new NestedTypeQualifier(declaration.Identifier.Text, nestedTypes)
            : null;
    }

    private static bool IsSupportedMethod(MethodDeclarationSyntax method)
    {
        var parameters = method.ParameterList.Parameters;

        return method.TypeParameterList is null
               && !HasModifier(method.Modifiers, SyntaxKind.StaticKeyword)
               && !HasModifier(method.Modifiers, SyntaxKind.AbstractKeyword)
               && method.ReturnType is not RefTypeSyntax
               && parameters.Count < 2
               && parameters.All(static parameter => parameter.Modifiers.Count < 1);
    }

    private static CrumbModel ReadCrumb(
        MethodDeclarationSyntax method,
        string className,
        string classFullName,
        NestedTypeQualifier? qualifier,
        ISet<string> overloaded)
    {
        var name = method.Identifier.Text;
        var parameterCount = method.ParameterList.Parameters.Count;
        var attribute = FindAttribute(method, "Crumb")!;
        var key = ReadString(attribute, "Key");

        if (string.IsNullOrWhiteSpace(key))
        {
            key = CrumbKeyCalculator.Calculate(classFullName, className, name, genericArity: 0, parameterCount);
        }

        var grainName = className + name;

        if (overloaded.Contains(name))
        {
            var signature = string.Join(",", method.ParameterList.Parameters.Select(static parameter => parameter.Type?.ToString()));
            grainName += $"_{MurmurHash3.Hash32(Encoding.UTF8.GetBytes(signature)):x8}";
        }

        var (output, isAsync) = ReadReturn(method.ReturnType, qualifier);
        var inputSyntax = method.ParameterList.Parameters.FirstOrDefault()?.Type;

        return new CrumbModel(
            CreateIdentity(classFullName, name, parameterCount),
            name,
            grainName,
            key!,
            inputSyntax is null ? null : TypeText(inputSyntax, qualifier),
            output,
            isAsync,
            ReadBoolean(attribute, "IsSingleAndSynchronized"),
            new EquatableArray<CrumbActionModel>(ReadActions(method)));
    }

    private static (string? Output, bool IsAsync) ReadReturn(TypeSyntax type, NestedTypeQualifier? qualifier)
    {
        var name = type switch
        {
            QualifiedNameSyntax qualified => qualified.Right,
            AliasQualifiedNameSyntax alias => alias.Name,
            _ => type,
        };

        return name switch
        {
            PredefinedTypeSyntax predefined when predefined.Keyword.IsKind(SyntaxKind.VoidKeyword) => (null, false),
            IdentifierNameSyntax { Identifier.Text: "Task" or "ValueTask" } => (null, true),
            GenericNameSyntax { Identifier.Text: "Task" or "ValueTask", TypeArgumentList.Arguments.Count: 1 } generic
                => (TypeText(generic.TypeArgumentList.Arguments[0], qualifier), true),
            _ => (TypeText(type, qualifier), false),
        };
    }

    private static string TypeText(TypeSyntax type, NestedTypeQualifier? qualifier)
    {
        return (qualifier?.Visit(type) ?? type).WithoutTrivia().ToString();
    }

    private static ImmutableArray<CrumbActionModel> ReadActions(MethodDeclarationSyntax method)
    {
        var actions = ImmutableArray.CreateBuilder<CrumbActionModel>();

        foreach (var attribute in method.AttributeLists.SelectMany(static list => list.Attributes))
        {
            switch (SimpleName(attribute))
            {
                case "TimeAction" when ReadPositionalString(attribute) is { } cron:
                    actions.Add(new CrumbActionModel(CrumbActionType.Time, Cron: cron, TimeZone: ReadString(attribute, "TimeZone")));
                    break;

                case "MessageAction":
                    actions.Add(new CrumbActionModel(CrumbActionType.Message, ContextKey: ReadString(attribute, "QueueKey")));
                    break;

                case "VolumeAction":
                    actions.Add(new CrumbActionModel(CrumbActionType.Volume, ContextKey: ReadString(attribute, "VolumeKey"), Filter: ReadString(attribute, "PathFilter")));
                    break;
            }
        }

        return actions.ToImmutable();
    }

    private static AttributeSyntax? FindAttribute(MethodDeclarationSyntax method, string name)
    {
        return method.AttributeLists
            .SelectMany(static list => list.Attributes)
            .FirstOrDefault(attribute => SimpleName(attribute) == name);
    }

    /// <summary>The name of an attribute without its namespace and the optional Attribute suffix.</summary>
    private static string SimpleName(AttributeSyntax attribute)
    {
        var name = attribute.Name switch
        {
            QualifiedNameSyntax qualified => qualified.Right.Identifier.Text,
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.Text,
            SimpleNameSyntax simple => simple.Identifier.Text,
            _ => string.Empty,
        };

        const string suffix = "Attribute";
        return name.EndsWith(suffix, StringComparison.Ordinal) ? name.Substring(0, name.Length - suffix.Length) : name;
    }

    private static string? ReadString(AttributeSyntax attribute, string property)
    {
        var argument = attribute.ArgumentList?.Arguments
            .FirstOrDefault(argument => argument.NameEquals?.Name.Identifier.Text == property);

        return argument?.Expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression)
            ? literal.Token.ValueText
            : null;
    }

    private static string? ReadPositionalString(AttributeSyntax attribute)
    {
        var argument = attribute.ArgumentList?.Arguments.FirstOrDefault(static argument => argument.NameEquals is null);

        return argument?.Expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression)
            ? literal.Token.ValueText
            : null;
    }

    private static bool ReadBoolean(AttributeSyntax attribute, string property)
    {
        return attribute.ArgumentList?.Arguments.Any(argument =>
            argument.NameEquals?.Name.Identifier.Text == property
            && argument.Expression.IsKind(SyntaxKind.TrueLiteralExpression)) == true;
    }

    private static bool HasModifier(SyntaxTokenList modifiers, SyntaxKind kind) => modifiers.Any(kind);
}
