using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace SimpleAgent.Build;

/// <summary>Checks whether collection getters share mutable storage with their callers.</summary>
internal static class SnapshotRules
{
    internal static bool ExposesStorage(SyntaxNodeAnalysisContext context, PropertyDeclarationSyntax property,
        AccessorDeclarationSyntax? getter) =>
        ExposesStorage(context, property.ExpressionBody ?? getter?.ExpressionBody, getter?.Body);

    internal static bool ExposesStorage(SyntaxNodeAnalysisContext context, ArrowExpressionClauseSyntax? arrow,
        BlockSyntax? block)
    {
        if (arrow?.Expression is { } expression)
        {
            return Shares(context, context.SemanticModel.GetOperation(expression, context.CancellationToken));
        }
        return block is { } body && body.DescendantNodes(node =>
            node is not (LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax))
            .OfType<ReturnStatementSyntax>().Any(statement => statement.Expression is { } value
                && Shares(context, context.SemanticModel.GetOperation(value, context.CancellationToken)));
    }

    private static bool Shares(SyntaxNodeAnalysisContext context, IOperation? operation, int depth = 0)
    {
        // Bound recursion even when editing an invalid initializer that refers to itself.
        if (depth >= MAX_DEPTH)
        {
            return false;
        }
        switch (operation)
        {
            case IConversionOperation conversion:
                return Shares(context, conversion.Operand, depth + 1);
            case ICoalesceOperation fallback:
                return Shares(context, fallback.Value, depth + 1) || Shares(context, fallback.WhenNull, depth + 1);
            case ISwitchExpressionOperation selection:
                return selection.Arms.Any(arm => Shares(context, arm.Value, depth + 1));
            case IObjectCreationOperation segment when segment.Type is INamedTypeSymbol
            { Name: "ArraySegment", Arity: 1 } type && type.ContainingNamespace.ToDisplayString() == "System":
                return segment.Arguments.Any(arg => arg.Parameter?.Type is IArrayTypeSymbol
                    && Shares(context, arg.Value, depth + 1));
            case IConditionalOperation choice:
                return Shares(context, choice.WhenTrue, depth + 1) || Shares(context, choice.WhenFalse, depth + 1);
            case ILocalReferenceOperation local:
                return ReachingValues.Of(context.Compilation, context.CancellationToken, local)
                    .Any(value => Shares(context, value, depth + 1));
            case IFieldReferenceOperation field:
                return ContractRules.Mutable(field.Field.Type);
            case IObjectCreationOperation wrapper when wrapper.Type?.Name is
                "ReadOnlyCollection" or "ReadOnlyDictionary"
                && wrapper.Type.ContainingNamespace.ToDisplayString() == "System.Collections.ObjectModel":
                return wrapper.Arguments.Any(arg => Shares(context, arg.Value, depth + 1));
            case IInvocationOperation factory when factory.TargetMethod.Name == "FromResult"
                && factory.TargetMethod.ContainingType.ToDisplayString() is "System.Threading.Tasks.Task"
                    or "System.Threading.Tasks.ValueTask":
                return factory.Arguments.Any(arg => Shares(context, arg.Value, depth + 1));
            case IObjectCreationOperation task when task.Type is INamedTypeSymbol { Name: "ValueTask", Arity: 1 }
                && task.Type.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks":
                return task.Arguments.Any(arg => Shares(context, arg.Value, depth + 1));
            case IInvocationOperation view when IsView(view):
                return Shares(context, view.Instance, depth + 1)
                    || view.Arguments.Any(arg => Shares(context, arg.Value, depth + 1))
                    || Nested(view.Type) && ShallowCopy(context, view, depth);
            case IObjectCreationOperation creation when Nested(creation.Type):
                return creation.Arguments.Any(arg => Nested(arg.Value.Type));
            case IInvocationOperation call when Nested(call.Type)
                && call.TargetMethod.ContainingNamespace.ToDisplayString() is "System.Linq"
                    or "System.Collections.Immutable" or "System.Collections.Generic":
                return ShallowCopy(context, call, depth);
            default:
                return false;
        }
    }

    private static bool IsView(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        if (method.Name == "AsReadOnly")
        {
            return method.ContainingType.Name is "List" or "Array";
        }
        return method.ContainingType.ToDisplayString() == "System.Linq.Enumerable"
            && method.Name is "Where" or "Select" or "SelectMany" or "AsEnumerable" or "Skip" or "Take"
                or "Distinct" or "OrderBy" or "OrderByDescending" or "Reverse" or "Cast" or "OfType"
                or "Append" or "Prepend" or "Concat" or "Union" or "Intersect" or "Except" or "Zip"
                or "SkipWhile" or "TakeWhile" or "ThenBy" or "ThenByDescending" or "DistinctBy" or "GroupBy"
                or "UnionBy" or "IntersectBy" or "ExceptBy" or "GroupJoin" or "Join" or "DefaultIfEmpty"
                or "SkipLast" or "TakeLast" or "Chunk" or "Order" or "OrderDescending";
    }

    private static bool SharedElement(SyntaxNodeAnalysisContext context, IOperation value, int depth)
    {
        if (depth >= MAX_DEPTH)
        {
            return false;
        }
        if (value is ILocalReferenceOperation local)
        {
            return ReachingValues.Of(context.Compilation, context.CancellationToken, local)
                .Any(source => SharedElement(context, source, depth + 1));
        }
        if (value is IConversionOperation conversion)
        {
            return SharedElement(context, conversion.Operand, depth + 1);
        }
        return value is IParameterReferenceOperation or IPropertyReferenceOperation or IArrayElementReferenceOperation
            || Shares(context, value, depth + 1);
    }

    private static bool ShallowCopy(SyntaxNodeAnalysisContext context, IInvocationOperation call, int depth)
    {
        if (call.TargetMethod.Name is not ("ToDictionary" or "ToImmutableDictionary" or "ToArray"
            or "ToList" or "ToImmutableArray" or "ToImmutableList" or "ToHashSet" or "Select"))
        {
            return false;
        }
        var selectors = call.Arguments.Where(arg => arg.Parameter?.Name is "keySelector" or "elementSelector"
            or "selector" or "valueSelector").ToArray();
        if (selectors.Length == 0)
        {
            var source = call.Instance ?? call.Arguments.FirstOrDefault()?.Value;
            while (source is IConversionOperation conversion)
            {
                source = conversion.Operand;
            }
            return source is IInvocationOperation { TargetMethod.Name: "Select" } projection
                ? ShallowCopy(context, projection, depth + 1) : Nested(source?.Type);
        }
        foreach (var selector in selectors)
        {
            if (selector.Value is not IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda })
            {
                continue;
            }
            foreach (var result in lambda.Body.Descendants().OfType<IReturnOperation>())
            {
                if (result.ReturnedValue is { Type: { } type } value && ContractRules.Mutable(type)
                    && SharedElement(context, value, depth + 1))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool Nested(ITypeSymbol? type) => type switch
    {
        IArrayTypeSymbol array => ContractRules.Mutable(array.ElementType),
        INamedTypeSymbol collection when collection.ContainingNamespace.ToDisplayString()
            is "System.Collections.Generic" or "System.Collections.Immutable" =>
            collection.TypeArguments.Any(ContractRules.Mutable),
        _ => false
    };

    private const int MAX_DEPTH = 16;
}
