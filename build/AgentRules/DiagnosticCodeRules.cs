using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace SimpleAgent.Build;

/// <summary>Protects stable diagnostic identifiers while leaving display messages and ordinary data alone.</summary>
internal static class DiagnosticCodeRules
{
    internal static void Check(OperationAnalysisContext context)
    {
        var argument = (IArgumentOperation)context.Operation;
        if (argument.Parameter is not { Type.SpecialType: SpecialType.System_String } parameter
            || !string.Equals(parameter.Name, "code", StringComparison.OrdinalIgnoreCase)
            || parameter.ContainingType is not { } owner || !IsDiagnostic(owner.Name))
        {
            return;
        }
        foreach (var literal in argument.Value.DescendantsAndSelf().OfType<ILiteralOperation>())
        {
            if (literal.ConstantValue.Value is string value && !literal.IsImplicit)
            {
                context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.DiagnosticCode,
                    literal.Syntax.GetLocation(), value));
            }
        }
    }

    private static bool IsDiagnostic(string type) => type.EndsWith("Issue", StringComparison.Ordinal)
        || type.EndsWith("Failure", StringComparison.Ordinal) || type.EndsWith("Error", StringComparison.Ordinal)
        || type.EndsWith("Diagnostic", StringComparison.Ordinal) || type.EndsWith("Rejection", StringComparison.Ordinal)
        || type.EndsWith("Repair", StringComparison.Ordinal);
}
