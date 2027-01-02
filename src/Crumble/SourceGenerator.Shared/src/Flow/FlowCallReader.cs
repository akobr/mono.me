using _42.Crumble.SourceGenerator.Discovery;
using _42.Crumble.SourceGenerator.Validation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace _42.Crumble.SourceGenerator.Flow;

/// <summary>
/// Finds the calls of <c>FlowClientCrumbExtensions</c> and the crumb that each one names, in the standard phase, which
/// has the semantic model.
/// </summary>
internal static class FlowCallReader
{
    /// <summary>Whether the generator looks at <paramref name="node"/>: an invocation by the name of one of the methods.</summary>
    public static bool IsCandidate(SyntaxNode node)
    {
        var name = (node as InvocationExpressionSyntax)?.Expression switch
        {
            MemberAccessExpressionSyntax access => access.Name,
            MemberBindingExpressionSyntax binding => binding.Name,
            SimpleNameSyntax simple => simple,
            _ => null,
        };

        return IsName(name?.Identifier.ValueText);
    }

    /// <summary>
    /// Finds what replaces a call. Nothing is reported from here, because the generator does not see what other generators
    /// write: a call without a crumb is left out, and the types of the call are not looked at.
    /// </summary>
    public static FlowCallModel? Read(GeneratorSyntaxContext context, CancellationToken token)
    {
        var syntax = (InvocationExpressionSyntax)context.Node;

        if (context.SemanticModel.GetOperation(syntax, token) is not IInvocationOperation call
            || !IsFlowMethod(call.TargetMethod, context.SemanticModel.Compilation)
            || Check(call, context.SemanticModel.Compilation).Key is not { } key
            || context.SemanticModel.GetInterceptableLocation(syntax, token) is not { } location)
        {
            return null;
        }

        return new FlowCallModel(FormOf(call.TargetMethod), key, location.Version, location.Data);
    }

    /// <summary>Whether <paramref name="method"/> is one of the extension methods the generator wrote into this project.</summary>
    public static bool IsFlowMethod(IMethodSymbol method, Compilation compilation)
    {
        return IsName(method.Name)
               && method.ContainingType is { Name: FlowClientExtensions.ClassName, ContainingType: null } type
               && type.ContainingNamespace.ToDisplayString() == FlowClientExtensions.Namespace
               && SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly);
    }

    /// <summary>Finds the crumb of a call, and checks that the types of the call are the ones of the crumb.</summary>
    public static FlowCallCheck Check(IInvocationOperation call, Compilation compilation)
    {
        if (FindMethod(FindArgument(call)) is not { } method)
        {
            return FlowCallCheck.NotACrumb(FindArgument(call).Syntax.ToString(), "it is not the name of a method");
        }

        var name = $"{method.ContainingType.ToDisplayString(CrumbValidator.FullNameFormat)}.{method.Name}";
        var attribute = method.GetAttributes().FirstOrDefault(static attribute => attribute.AttributeClass?.ToDisplayString() == CrumbValidator.CrumbAttributeName);

        if (attribute is null)
        {
            return FlowCallCheck.NotACrumb(name, "the method has no [Crumb] of its own");
        }

        // C# allows the attribute there, but the generator reads only the methods of a class
        if (method.MethodKind == MethodKind.LocalFunction)
        {
            return FlowCallCheck.NotACrumb(name, "a local function cannot be a crumb");
        }

        var key = FindKey(method, attribute);

        // the generator runs in this project, and reports a crumb of it that it did not find, but not one of a library
        if (!SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, compilation.Assembly) && !HasKey(method, key))
        {
            return FlowCallCheck.NotACrumb(
                name,
                $"its assembly '{method.ContainingAssembly.Name}' has no crumb with the key '{key}', so it was built without the source generator of Crumble or with another version of it");
        }

        return FindMismatch(call.TargetMethod, method, compilation) is var (crumb, wanted)
            ? FlowCallCheck.Mismatch(key, name, crumb, wanted)
            : FlowCallCheck.Found(key);
    }

    /// <summary>The value of the parameter <c>crumb</c>. The arguments of an operation are in the order of the source.</summary>
    public static IOperation FindArgument(IInvocationOperation call)
    {
        return call.Arguments.First(static argument => argument.Parameter?.Name == FlowCallForm.CrumbParameter).Value;
    }

    private static bool IsName(string? method) => method is FlowCallForm.ExecuteMethod or FlowCallForm.StartMethod;

    private static FlowCallForm FormOf(IMethodSymbol method)
    {
        return FlowCallForm.All.Single(form =>
            form.Method == method.Name
            && form.HasInput == (FindTypeArgument(method, FlowCallForm.InputTypeParameter) is not null)
            && form.HasOutput == (FindTypeArgument(method, FlowCallForm.OutputTypeParameter) is not null));
    }

    private static IMethodSymbol? FindMethod(IOperation argument)
    {
        while (argument is IConversionOperation conversion)
        {
            argument = conversion.Operand;
        }

        return argument is IDelegateCreationOperation { Target: IMethodReferenceOperation { Method: { MethodKind: not MethodKind.DelegateInvoke } method } }
            ? method
            : null;
    }

    private static string FindKey(IMethodSymbol method, AttributeData attribute)
    {
        var key = attribute.NamedArguments.FirstOrDefault(static argument => argument.Key == "Key").Value.Value as string;

        return string.IsNullOrWhiteSpace(key)
            ? CrumbKeyCalculator.Calculate(
                method.ContainingType.ToDisplayString(CrumbValidator.FullNameFormat),
                method.ContainingType.Name,
                method.Name,
                method.Arity,
                method.Parameters.Length)
            : key!;
    }

    private static bool HasKey(IMethodSymbol method, string key)
    {
        var @namespace = method.ContainingNamespace.IsGlobalNamespace
            ? string.Empty
            : $"{method.ContainingNamespace.ToDisplayString(CrumbValidator.FullNameFormat)}.";

        return method.ContainingAssembly
            .GetTypeByMetadataName($"{@namespace}CrumbKeys+{method.ContainingType.Name}")
            ?.GetMembers()
            .OfType<IFieldSymbol>()
            .Any(field => field.HasConstantValue && field.ConstantValue as string == key) == true;
    }

    /// <summary>What the crumb has and what the call wants instead, or <see langword="null"/> when they fit.</summary>
    /// <remarks>
    /// The rules of <c>IFlowClient</c> for each host: an input may be of a derived type, an output must be the same type for
    /// the runtime, which knows no nullability and no names of tuple elements, and an output may be ignored. They are what
    /// the contracts of the grains on Orleans allow.
    /// </remarks>
    private static (string Crumb, string Wanted)? FindMismatch(IMethodSymbol call, IMethodSymbol crumb, Compilation compilation)
    {
        if (crumb.Parameters.Length > 1)
        {
            return null; // CRUMB0003
        }

        var passed = FindTypeArgument(call, FlowCallForm.InputTypeParameter);
        var input = crumb.Parameters.FirstOrDefault()?.Type;

        if ((passed, input) is not (null, null)
            && (passed is null || input is null || !IsInputAccepted(passed, input)))
        {
            return (
                input is null ? "takes no input" : $"takes an input of the type '{input.ToDisplayString()}'",
                passed is null ? "passes none" : $"passes one of the type '{passed.ToDisplayString()}'");
        }

        var wanted = FindTypeArgument(call, FlowCallForm.OutputTypeParameter);
        var output = CrumbValidator.FindOutput(crumb);

        if (wanted is not null && (output is null || !IsSame(output, wanted)))
        {
            return (
                output is null ? "returns no output" : $"returns an output of the type '{output.ToDisplayString()}'",
                $"asks for one of the type '{wanted.ToDisplayString()}'");
        }

        return null;

        bool IsSame(ITypeSymbol from, ITypeSymbol to)
        {
            return IsUnknown(from) || IsUnknown(to) || compilation.ClassifyConversion(from, to).IsIdentity;
        }

        bool IsInputAccepted(ITypeSymbol from, ITypeSymbol to)
        {
            return IsSame(from, to) || compilation.ClassifyConversion(from, to) is { IsImplicit: true, IsReference: true };
        }

        // the compiler reports the type
        static bool IsUnknown(ITypeSymbol type) => type.TypeKind == TypeKind.Error;
    }

    private static ITypeSymbol? FindTypeArgument(IMethodSymbol method, string typeParameter)
    {
        for (var index = 0; index < method.TypeParameters.Length; index++)
        {
            if (method.TypeParameters[index].Name == typeParameter)
            {
                return method.TypeArguments[index];
            }
        }

        return null;
    }
}
