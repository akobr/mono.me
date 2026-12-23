using System.Collections.Immutable;
using _42.Crumble.SourceGenerator.Validation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace _42.Crumble.SourceGenerator.Flow;

/// <summary>
/// Reports each use of the methods that take a delegate which would not run the crumb it names. The generator itself
/// reports nothing about them.
/// </summary>
/// <remarks>
/// The generator does not see what other generators write: neither a call in the code of a Razor file, nor the types and
/// members of such code in a call of an ordinary file. So it would report right calls, and miss wrong ones. An analyzer
/// sees the finished compilation, and can ask the compiler which calls have an interceptor.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class FlowCallAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
    [
        CrumbDiagnostics.NotACrumb,
        CrumbDiagnostics.CallMismatch,
        CrumbDiagnostics.CallNotReplaced,
    ];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterOperationAction(AnalyzeCall, OperationKind.Invocation);
        context.RegisterOperationAction(AnalyzeDynamicCall, OperationKind.DynamicInvocation);
        context.RegisterOperationAction(AnalyzeReference, OperationKind.MethodReference);
    }

    private static void AnalyzeCall(OperationAnalysisContext context)
    {
        var call = (IInvocationOperation)context.Operation;

        if (!FlowCallReader.IsFlowMethod(call.TargetMethod, context.Compilation))
        {
            return;
        }

        var argument = FlowCallReader.FindArgument(call);

        // the compiler reports it
        if (argument.DescendantsAndSelf().Any(static operation => operation is IInvalidOperation))
        {
            return;
        }

        var check = FlowCallReader.Check(call, context.Compilation);

        if (check.Problem is not null)
        {
            context.ReportDiagnostic(Diagnostic.Create(check.Problem, argument.Syntax.GetLocation(), check.Arguments));
        }
        else if (FindReplacement(call, context.CancellationToken) != check.Key)
        {
            ReportNotReplaced(context);
        }
    }

    /// <summary>
    /// The key that the generator wrote for the call, or <see langword="null"/>. It is another one than the key of the
    /// crumb when the code of another generator makes the call name another overload.
    /// </summary>
    private static string? FindReplacement(IInvocationOperation call, CancellationToken token)
    {
        return call.Syntax is InvocationExpressionSyntax syntax && call.SemanticModel?.GetInterceptorMethod(syntax, token) is { } interceptor
            ? FlowInterceptorEmitter.FindKey(interceptor, token)
            : null;
    }

    /// <summary>A call with a dynamic argument, which the runtime binds.</summary>
    private static void AnalyzeDynamicCall(OperationAnalysisContext context)
    {
        if (((IDynamicInvocationOperation)context.Operation).Operation is IDynamicMemberReferenceOperation { ContainingType: { } type } member
            && type.GetMembers(member.MemberName).OfType<IMethodSymbol>().Any(method => FlowCallReader.IsFlowMethod(method, context.Compilation)))
        {
            ReportNotReplaced(context);
        }
    }

    private static void AnalyzeReference(OperationAnalysisContext context)
    {
        if (FlowCallReader.IsFlowMethod(((IMethodReferenceOperation)context.Operation).Method, context.Compilation))
        {
            ReportNotReplaced(context);
        }
    }

    private static void ReportNotReplaced(OperationAnalysisContext context)
    {
        var syntax = context.Operation.Syntax;
        context.ReportDiagnostic(Diagnostic.Create(CrumbDiagnostics.CallNotReplaced, syntax.GetLocation(), syntax.ToString()));
    }
}
