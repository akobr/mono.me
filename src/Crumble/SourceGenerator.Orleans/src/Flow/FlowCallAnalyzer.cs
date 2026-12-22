using System.Collections.Immutable;
using _42.Crumble.SourceGenerator.Validation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace _42.Crumble.SourceGenerator.Flow;

/// <summary>
/// Reports each use of the methods that take a delegate which nothing replaced, so that it does not fail at run time.
/// </summary>
/// <remarks>
/// The generator does not see the code of other generators, such as the one of a Razor file, nor a use that is not a call
/// by name. An analyzer sees the finished compilation and can ask the compiler which calls have an interceptor.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class FlowCallAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [CrumbDiagnostics.CallNotReplaced];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterOperationAction(AnalyzeCall, OperationKind.Invocation);
        context.RegisterOperationAction(AnalyzeReference, OperationKind.MethodReference);
    }

    private static void AnalyzeCall(OperationAnalysisContext context)
    {
        var call = (IInvocationOperation)context.Operation;

        if (FlowCallReader.IsFlowMethod(call.TargetMethod, context.Compilation)
            && !IsReplaced(call, context.CancellationToken)
            && !IsReportedByGenerator(call, context))
        {
            Report(context);
        }
    }

    private static void AnalyzeReference(OperationAnalysisContext context)
    {
        if (FlowCallReader.IsFlowMethod(((IMethodReferenceOperation)context.Operation).Method, context.Compilation))
        {
            Report(context);
        }
    }

    private static bool IsReplaced(IInvocationOperation call, CancellationToken token)
    {
        return call.Syntax is InvocationExpressionSyntax syntax
               && call.SemanticModel?.GetInterceptorMethod(syntax, token) is not null;
    }

    private static bool IsReportedByGenerator(IInvocationOperation call, OperationAnalysisContext context)
    {
        return !context.IsGeneratedCode
               && FlowCallReader.IsCandidate(call.Syntax)
               && FlowCallReader.Check(call, context.Compilation).Problem is not null;
    }

    private static void Report(OperationAnalysisContext context)
    {
        var syntax = context.Operation.Syntax;
        context.ReportDiagnostic(Diagnostic.Create(CrumbDiagnostics.CallNotReplaced, syntax.GetLocation(), syntax.ToString()));
    }
}
