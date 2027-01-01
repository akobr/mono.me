using System.Collections.Immutable;
using _42.Crumble.SourceGenerator.Discovery;
using _42.Crumble.SourceGenerator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Crumble.SourceGenerator.Validation;

/// <summary>
/// Checks crumbs with the semantic model, in the standard phase, where the generated grains are already in the
/// compilation. It turns what the syntax-only reader cannot see or does not generate into a clear message.
/// </summary>
internal static class CrumbValidator
{
    public const string CrumbAttributeName = "_42.Crumble.CrumbAttribute";

    internal static readonly SymbolDisplayFormat FullNameFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces);

    public static CrumbDeclaration ReadDeclaration(GeneratorAttributeSyntaxContext context, CancellationToken token)
    {
        var method = (IMethodSymbol)context.TargetSymbol;
        var syntax = (MethodDeclarationSyntax)context.TargetNode;
        var type = method.ContainingType;
        var classFullName = type.ToDisplayString(FullNameFormat);
        var name = $"{classFullName}.{method.Name}";
        var location = syntax.Identifier.GetLocation();
        var problems = ImmutableArray.CreateBuilder<CrumbProblem>();

        CrumbProblem Problem(DiagnosticDescriptor descriptor, params string[] arguments)
        {
            var span = location.GetLineSpan();
            return new CrumbProblem(
                descriptor.Id,
                span.Path,
                location.SourceSpan,
                span.Span,
                new EquatableArray<string>(arguments.ToImmutableArray()));
        }

        var classProblem = FindClassProblem(type);
        var methodProblem = FindMethodProblem(method, syntax);

        if (classProblem is not null)
        {
            problems.Add(Problem(CrumbDiagnostics.UnsupportedClass, name, classProblem));
        }

        if (methodProblem is not null)
        {
            problems.Add(Problem(CrumbDiagnostics.UnsupportedMethod, name, methodProblem));
        }

        var isGenerated = classProblem is null && methodProblem is null;

        foreach (var attribute in method.GetAttributes())
        {
            token.ThrowIfCancellationRequested();
            CheckAttribute(attribute, method, name, problems, Problem, token);
        }

        if (isGenerated)
        {
            foreach (var used in EnumerateTypes(method))
            {
                if (FindTypeWithoutSerializer(used) is { } missing)
                {
                    problems.Add(Problem(CrumbDiagnostics.MissingSerializer, name, missing.ToDisplayString()));
                }
            }

            CheckNestedTypes(context.SemanticModel, syntax, type, name, problems, Problem, token);

            if (!problems.Any(static problem => problem.DescriptorId == CrumbDiagnostics.TypeNeedsQualifying.Id))
            {
                CheckMisreadTypes(method, syntax, name, problems, Problem);
            }
        }

        return new CrumbDeclaration(
            CrumbSyntaxReader.CreateIdentity(classFullName, syntax),
            isGenerated,
            Problem(CrumbDiagnostics.NotDiscovered, name),
            new EquatableArray<CrumbProblem>(problems.ToImmutable()));
    }

    /// <param name="isExpectedPhase">
    /// <c>false</c> when the grains had to be written in the standard phase, although the sources came as additional files.
    /// </param>
    public static void Report(
        SourceProductionContext output,
        ImmutableArray<CrumbDeclaration> declarations,
        ImmutableArray<CrumbFileModel> files,
        bool isExpectedPhase)
    {
        foreach (var problem in declarations.SelectMany(static declaration => declaration.Problems))
        {
            output.ReportDiagnostic(problem.ToDiagnostic());
        }

        var generated = files
            .SelectMany(static file => file.Classes)
            .SelectMany(static @class => @class.Crumbs)
            .ToArray();

        foreach (var group in generated.GroupBy(static crumb => crumb.Key, StringComparer.Ordinal).Where(static group => group.Count() > 1))
        {
            var names = string.Join(", ", group.Select(static crumb => $"'{crumb.Identity}'"));
            output.ReportDiagnostic(Diagnostic.Create(CrumbDiagnostics.DuplicateKey, Location.None, names, group.Key));
        }

        // not renamed automatically: a file is generated on its own, and the name is the identity of the grain in Orleans
        foreach (var group in files
                     .SelectMany(static file => file.Classes)
                     .SelectMany(static @class => @class.Crumbs.Select(crumb => (Name: $"{@class.Namespace}.{crumb.GrainClassName}", crumb.Identity)))
                     .GroupBy(static grain => grain.Name, static grain => grain.Identity, StringComparer.Ordinal)
                     .Where(static group => group.Count() > 1))
        {
            var names = string.Join(", ", group.Select(static identity => $"'{identity}'"));
            output.ReportDiagnostic(Diagnostic.Create(CrumbDiagnostics.DuplicateGrain, Location.None, names, group.Key.TrimStart('.')));
        }

        if (isExpectedPhase)
        {
            ReportDifferences(output, declarations, generated);
        }
        else if (generated.Length > 0)
        {
            // Not compared here: a host without the phase is an editor with its own Roslyn, and such a host may hide a
            // source file that is also an additional file. The reader would find every crumb and the compiler none.
            output.ReportDiagnostic(Diagnostic.Create(CrumbDiagnostics.NoPreCompilationPhase, Location.None));
        }
    }

    /// <summary>The type of the output of a crumb, without the task around it, or <see langword="null"/>.</summary>
    internal static ITypeSymbol? FindOutput(IMethodSymbol method)
    {
        if (method.ReturnsVoid)
        {
            return null;
        }

        return IsTask(method.ReturnType)
            ? ((INamedTypeSymbol)method.ReturnType).TypeArguments.FirstOrDefault()
            : method.ReturnType;
    }

    /// <summary>Compares what the compiler sees with what the syntax-only reader generated.</summary>
    private static void ReportDifferences(SourceProductionContext output, ImmutableArray<CrumbDeclaration> declarations, CrumbModel[] generated)
    {
        var generatedIdentities = new HashSet<string>(generated.Select(static crumb => crumb.Identity), StringComparer.Ordinal);
        var declaredIdentities = new HashSet<string>(declarations.Select(static declaration => declaration.Identity), StringComparer.Ordinal);

        foreach (var declaration in declarations)
        {
            if (declaration.IsGenerated && !generatedIdentities.Contains(declaration.Identity))
            {
                output.ReportDiagnostic(declaration.NotDiscoveredProblem.ToDiagnostic());
            }
        }

        foreach (var crumb in generated)
        {
            if (!declaredIdentities.Contains(crumb.Identity))
            {
                output.ReportDiagnostic(Diagnostic.Create(CrumbDiagnostics.NotACrumbAttribute, Location.None, crumb.Identity));
            }
        }
    }

    private static string? FindClassProblem(INamedTypeSymbol type)
    {
        return type switch
        {
            { TypeKind: not TypeKind.Class } => "must be a class",
            { ContainingType: not null } => "must not be nested in another type",
            { IsGenericType: true } => "must not be generic",
            { IsAbstract: true } or { IsStatic: true } => "must be possible to instantiate, so not abstract or static",
            { DeclaredAccessibility: not Accessibility.Public } => "must be public",
            _ => null,
        };
    }

    private static string? FindMethodProblem(IMethodSymbol method, MethodDeclarationSyntax syntax)
    {
        if (method.IsStatic)
        {
            return "static methods are not supported";
        }

        if (method.IsGenericMethod)
        {
            return "generic methods are not supported";
        }

        if (method.IsAbstract)
        {
            return "abstract methods are not supported";
        }

        if (method.Parameters.Length > 1)
        {
            return "a crumb takes at most one parameter, wrap several values in a model";
        }

        if (syntax.ParameterList.Parameters.Any(static parameter => parameter.Modifiers.Count > 0))
        {
            return "parameter modifiers, such as ref, out or params, are not supported";
        }

        return method.ReturnsByRef || method.ReturnsByRefReadonly
            ? "ref returns are not supported"
            : null;
    }

    private static void CheckAttribute(
        AttributeData attribute,
        IMethodSymbol method,
        string name,
        ImmutableArray<CrumbProblem>.Builder problems,
        Func<DiagnosticDescriptor, string[], CrumbProblem> problem,
        CancellationToken token)
    {
        var attributeType = attribute.AttributeClass;

        if (attributeType is null || attributeType.ContainingNamespace.ToDisplayString() != "_42.Crumble")
        {
            return;
        }

        var shortName = attributeType.Name.Replace("Attribute", string.Empty);

        switch (attributeType.Name)
        {
            case "TimeEventAttribute" when !TakesSingle(method, static type => type.SpecialType == SpecialType.System_DateTime):
                problems.Add(problem(CrumbDiagnostics.EventMismatch, [name, shortName, "DateTime"]));
                break;

            case "MessageEventAttribute" when !TakesSingle(method, static type => type.SpecialType == SpecialType.System_String || IsMessageModel(type)):
                problems.Add(problem(CrumbDiagnostics.EventMismatch, [name, shortName, "string or MessageModel"]));
                break;

            case "VolumeEventAttribute" when !TakesSingle(method, static type => type.SpecialType == SpecialType.System_String):
                problems.Add(problem(CrumbDiagnostics.EventMismatch, [name, shortName, "string"]));
                break;
        }

        if (attributeType.Name is not ("CrumbAttribute" or "TimeEventAttribute" or "MessageEventAttribute" or "VolumeEventAttribute"))
        {
            return;
        }

        if (attribute.ApplicationSyntaxReference?.GetSyntax(token) is not AttributeSyntax { ArgumentList: { } arguments })
        {
            return;
        }

        foreach (var argument in arguments.Arguments)
        {
            if (argument.Expression is not LiteralExpressionSyntax)
            {
                problems.Add(problem(CrumbDiagnostics.NonLiteralArgument, [argument.Expression.ToString(), shortName, name]));
            }
        }
    }

    private static bool IsMessageModel(ITypeSymbol type) => type.ToDisplayString(FullNameFormat) == "_42.Crumble.MessageModel";

    private static bool TakesSingle(IMethodSymbol method, Func<ITypeSymbol, bool> isExpected)
    {
        return method.Parameters.Length == 1 && isExpected(method.Parameters[0].Type);
    }

    private static IEnumerable<ITypeSymbol> EnumerateTypes(IMethodSymbol method)
    {
        foreach (var parameter in method.Parameters)
        {
            yield return parameter.Type;
        }

        if (FindOutput(method) is { } output)
        {
            yield return output;
        }
    }

    private static bool IsTask(ITypeSymbol type)
    {
        return type is INamedTypeSymbol { Name: "Task" or "ValueTask" }
               && type.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks";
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
                if (named.SpecialType != SpecialType.None || named.TypeKind == TypeKind.Enum || named.IsTupleType || IsFrameworkType(named) || IsMessageModel(named))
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

    private static void CheckNestedTypes(
        SemanticModel model,
        MethodDeclarationSyntax syntax,
        INamedTypeSymbol type,
        string name,
        ImmutableArray<CrumbProblem>.Builder problems,
        Func<DiagnosticDescriptor, string[], CrumbProblem> problem,
        CancellationToken token)
    {
        if (syntax.Parent is not TypeDeclarationSyntax declaration)
        {
            return;
        }

        var written = declaration.Members.OfType<BaseTypeDeclarationSyntax>().Select(static member => member.Identifier.ValueText).ToImmutableHashSet();
        var signature = syntax.ParameterList.Parameters
            .Select(static parameter => parameter.Type)
            .Append(syntax.ReturnType)
            .Where(static node => node is not null);

        foreach (var simpleName in signature.SelectMany(static node => node!.DescendantNodesAndSelf()).OfType<SimpleNameSyntax>())
        {
            var isQualifiedRight = simpleName.Parent is QualifiedNameSyntax qualified && qualified.Right == simpleName;

            if (isQualifiedRight
                || written.Contains(simpleName.Identifier.ValueText)
                || model.GetSymbolInfo(simpleName, token).Symbol is not INamedTypeSymbol { ContainingType: { } owner } nested)
            {
                continue;
            }

            for (var current = type; current is not null; current = current.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(owner, current))
                {
                    problems.Add(problem(CrumbDiagnostics.TypeNeedsQualifying, [name, simpleName.Identifier.Text, nested.ToDisplayString()]));
                    break;
                }
            }
        }
    }

    /// <summary>Reports a type of the signature that the syntax-only reader does not recognise as what it is.</summary>
    private static void CheckMisreadTypes(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        string name,
        ImmutableArray<CrumbProblem>.Builder problems,
        Func<DiagnosticDescriptor, string[], CrumbProblem> problem)
    {
        var isReadAsTask = FrameworkTypeReader.IsTask(syntax.ReturnType, out var result);
        var hasResult = method.ReturnType is INamedTypeSymbol { TypeArguments.Length: > 0 };

        // an alias of another file can hide the whole task, or only its result
        if (method.ReturnType.TypeKind != TypeKind.Error
            && (isReadAsTask != IsTask(method.ReturnType) || (isReadAsTask && (result is not null) != hasResult)))
        {
            Add(syntax.ReturnType, method.ReturnType);
        }

        // only a message event passes something else to a string than to another type
        if (syntax.ParameterList.Parameters.FirstOrDefault()?.Type is { } inputSyntax
            && method.Parameters[0].Type is { TypeKind: not TypeKind.Error } input
            && FrameworkTypeReader.IsString(inputSyntax) != (input.SpecialType == SpecialType.System_String)
            && method.GetAttributes().Any(static attribute => attribute.AttributeClass?.ToDisplayString() == "_42.Crumble.MessageEventAttribute"))
        {
            Add(inputSyntax, input);
        }

        void Add(TypeSyntax written, ITypeSymbol actual)
        {
            problems.Add(problem(
                CrumbDiagnostics.TypeMisread,
                [name, written.ToString(), actual.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)]));
        }
    }
}
