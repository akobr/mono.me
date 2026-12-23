using System.Collections.Immutable;
using _42.Crumble.SourceGenerator.Validation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace _42.Crumble.SourceGenerator.Flow;

/// <summary>
/// Reports each use of the methods that take a delegate which would fail at run time and which the generator did not
/// report.
/// </summary>
/// <remarks>
/// The generator does not see what other generators write: neither a call in the code of a Razor file, nor the types and
/// members of such code in a call of an ordinary file. It also does not see a use that is not a call by name. An analyzer
/// sees the finished compilation, can ask the compiler which calls have an interceptor, and checks them again.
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

        var interceptor = call.Syntax is InvocationExpressionSyntax syntax
            ? call.SemanticModel?.GetInterceptorMethod(syntax, context.CancellationToken)
            : null;

        if (interceptor is not null && FlowInterceptorEmitter.IsRefused(interceptor))
        {
            return;
        }

        var check = FlowCallReader.Check(call, context.Compilation);

        if (check.Problem is not null)
        {
            context.ReportDiagnostic(Diagnostic.Create(check.Problem, FlowCallReader.FindArgument(call).Syntax.GetLocation(), check.Arguments));
        }
        else if (interceptor is null)
        {
            ReportNotReplaced(context);
        }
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
