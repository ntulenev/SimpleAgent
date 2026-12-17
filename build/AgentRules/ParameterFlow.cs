using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace SimpleAgent.Build;

/// <summary>Follows paths on which a required argument can still reach a member access without a guard.</summary>
internal static class ParameterFlow
{
    internal static bool UnsafeAccess(SyntaxNodeAnalysisContext context, MethodDeclarationSyntax method,
        IParameterSymbol parameter)
    {
        if (method.Body is null && method.ExpressionBody is null
            || !method.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(access =>
                access.Expression is IdentifierNameSyntax name && name.Identifier.ValueText == parameter.Name)
            || context.SemanticModel.GetOperation(method, context.CancellationToken) is not IMethodBodyOperation body
            || body.Parent is not null)
        {
            return false;
        }

        var graph = ControlFlowGraph.Create(body, context.CancellationToken);
        var pending = new Stack<BasicBlock>();
        var visited = new HashSet<int>();
        pending.Push(graph.Blocks[0]);
        while (pending.Count != 0)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var block = pending.Pop();
            if (!block.IsReachable || !visited.Add(block.Ordinal))
            {
                continue;
            }

            bool guarded = false;
            foreach (var operation in block.Operations)
            {
                if (ReadsMember(operation, parameter))
                {
                    return true;
                }
                if (operation is IExpressionStatementOperation { Operation: IInvocationOperation invocation }
                    && Guards(invocation, parameter))
                {
                    guarded = true;
                    break;
                }
            }
            if (guarded)
            {
                continue;
            }
            if (block.BranchValue is { } test && ReadsMember(test, parameter))
            {
                return true;
            }

            bool? nullPath = NullBranch(block.BranchValue, parameter);
            bool onTrue = block.ConditionKind == ControlFlowConditionKind.WhenTrue;
            if (block.ConditionalSuccessor?.Destination is { } branch && (nullPath is null || nullPath == onTrue))
            {
                pending.Push(branch);
            }
            if (block.FallThroughSuccessor?.Destination is { } next && (nullPath is null || nullPath != onTrue))
            {
                pending.Push(next);
            }
        }
        return false;
    }

    private static bool ReadsMember(IOperation root, IParameterSymbol parameter) =>
        root.DescendantsAndSelf().OfType<IParameterReferenceOperation>().Any(reference =>
            SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter)
            && reference.Syntax.Parent is MemberAccessExpressionSyntax access && access.Expression == reference.Syntax);

    private static bool IsParameter(IOperation? value, IParameterSymbol parameter)
    {
        while (value is IConversionOperation { IsImplicit: true } conversion)
        {
            value = conversion.Operand;
        }
        return value is IParameterReferenceOperation reference
            && SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter);
    }

    private static bool Guards(IInvocationOperation call, IParameterSymbol parameter)
    {
        var method = call.TargetMethod;
        return (method.Name == "ThrowIfNull"
                    && method.ContainingType.ToDisplayString() == "System.ArgumentNullException"
                || method.Name is "ThrowIfNullOrEmpty" or "ThrowIfNullOrWhiteSpace"
                    && method.ContainingType.ToDisplayString() == "System.ArgumentException")
            && call.Arguments.Any(arg => arg.Parameter?.Ordinal == 0 && IsParameter(arg.Value, parameter));
    }

    private static bool? NullBranch(IOperation? test, IParameterSymbol parameter)
    {
        if (test is IUnaryOperation { OperatorKind: UnaryOperatorKind.Not } negation)
        {
            return !NullBranch(negation.Operand, parameter);
        }
        if (test is IIsPatternOperation pattern && IsParameter(pattern.Value, parameter))
        {
            return pattern.Pattern switch
            {
                IConstantPatternOperation { Value.ConstantValue: { HasValue: true, Value: null } } => true,
                INegatedPatternOperation
                {
                    Pattern: IConstantPatternOperation
                    { Value.ConstantValue: { HasValue: true, Value: null } }
                } => false,
                IRecursivePatternOperation or IDeclarationPatternOperation => false,
                _ => null
            };
        }
        if (test is IBinaryOperation comparison
            && comparison.OperatorKind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals
            && (IsParameter(comparison.LeftOperand, parameter) && IsNull(comparison.RightOperand)
                || IsParameter(comparison.RightOperand, parameter) && IsNull(comparison.LeftOperand)))
        {
            return comparison.OperatorKind == BinaryOperatorKind.Equals;
        }
        if (test is IInvocationOperation call
            && call.TargetMethod.ContainingType.SpecialType == SpecialType.System_String
            && call.TargetMethod.Name is "IsNullOrWhiteSpace" or "IsNullOrEmpty"
            && IsParameter(call.Arguments.FirstOrDefault()?.Value, parameter))
        {
            return true;
        }
        return null;
    }

    private static bool IsNull(IOperation value) => value.ConstantValue is { HasValue: true, Value: null };
}
