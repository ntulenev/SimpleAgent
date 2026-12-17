using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace SimpleAgent.Build;

/// <summary>Detects abandoned reader operations when the read itself supports cancellation.</summary>
internal static class ReadCancellationRules
{
    internal static void Check(OperationAnalysisContext context)
    {
        if (context.Operation is not IInvocationOperation
            {
                TargetMethod.Name: "WaitAsync",
                Instance: IInvocationOperation { Instance.Type: INamedTypeSymbol receiver } read
            } wait || wait.TargetMethod.ContainingType.Name != "Task"
            || wait.TargetMethod.ContainingNamespace.ToDisplayString() != "System.Threading.Tasks"
            || !TakesToken(wait.TargetMethod) || !read.Arguments.IsEmpty
            || read.TargetMethod.Name is not ("ReadLineAsync" or "ReadToEndAsync"))
        {
            return;
        }

        for (INamedTypeSymbol? type = receiver; type is not null; type = type.BaseType)
        {
            if (type.GetMembers(read.TargetMethod.Name).OfType<IMethodSymbol>().Any(candidate =>
                candidate.DeclaredAccessibility == Accessibility.Public && !candidate.IsStatic
                && candidate.Arity == 0 && TakesToken(candidate)))
            {
                context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.ReadCancellation,
                    wait.Syntax.GetLocation(), read.TargetMethod.Name));
                return;
            }
        }
    }

    private static bool TakesToken(IMethodSymbol method) =>
        method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None
        && method.Parameters[0].Type.ToDisplayString() == "System.Threading.CancellationToken";
}
