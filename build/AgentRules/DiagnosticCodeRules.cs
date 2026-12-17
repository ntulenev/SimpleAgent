using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace SimpleAgent.Build;

/// <summary>Protects stable diagnostic identifiers while leaving display messages and ordinary data alone.</summary>
internal static class DiagnosticCodeRules
{
    internal static void Check(OperationAnalysisContext context)
    {
        var (member, value) = context.Operation switch
        {
            IPropertyInitializerOperation property => (property.InitializedProperties.FirstOrDefault(), property.Value),
            IFieldInitializerOperation field
                when field.InitializedFields.FirstOrDefault() is { IsConst: false } targetField
                => (targetField, field.Value),
            IArgumentOperation argument => ((ISymbol?)argument.Parameter, argument.Value),
            ISimpleAssignmentOperation { Target: IMemberReferenceOperation target } assignment =>
                (target.Member, assignment.Value),
            _ => (null, null)
        };
        if (member?.ContainingType is not { } owner || !IsDiagnostic(owner.Name)
            || !string.Equals(member.Name, "code", StringComparison.OrdinalIgnoreCase)
            || value?.Type?.SpecialType != SpecialType.System_String)
        {
            return;
        }
        CheckValue(context, value, new HashSet<IOperation>());
    }

    private static void CheckValue(OperationAnalysisContext context, IOperation value, HashSet<IOperation> seen)
    {
        if (!seen.Add(value))
        {
            return;
        }
        foreach (var source in ReachingValues.Of(context, value))
        {
            switch (source)
            {
                case IInvocationOperation call when call.TargetMethod.ContainingType.SpecialType
                    == SpecialType.System_String && call.TargetMethod.Name is "Concat" or "Format":
                case IInterpolatedStringOperation:
                    context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.DiagnosticCode,
                        source.Syntax.GetLocation(), source.Syntax.ToString()));
                    break;
                case ILiteralOperation { IsImplicit: false, ConstantValue.Value: string code }:
                    context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.DiagnosticCode,
                        source.Syntax.GetLocation(), code));
                    break;
                case IConditionalOperation { WhenFalse: { } other } choice:
                    CheckValue(context, choice.WhenTrue, seen);
                    CheckValue(context, other, seen);
                    break;
                case ICoalesceOperation fallback:
                    CheckValue(context, fallback.Value, seen);
                    CheckValue(context, fallback.WhenNull, seen);
                    break;
                case ISwitchExpressionOperation selection:
                    foreach (var arm in selection.Arms)
                    {
                        CheckValue(context, arm.Value, seen);
                    }
                    break;
                case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add } sum:
                    CheckValue(context, sum.LeftOperand, seen);
                    CheckValue(context, sum.RightOperand, seen);
                    break;
            }
        }
    }

    private static bool IsDiagnostic(string type) => type.EndsWith("Issue", StringComparison.Ordinal)
        || type.EndsWith("Failure", StringComparison.Ordinal) || type.EndsWith("Error", StringComparison.Ordinal)
        || type.EndsWith("Diagnostic", StringComparison.Ordinal) || type.EndsWith("Rejection", StringComparison.Ordinal)
        || type.EndsWith("Repair", StringComparison.Ordinal);
}
