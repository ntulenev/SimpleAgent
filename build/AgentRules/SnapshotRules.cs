using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace SimpleAgent.Build;

/// <summary>Checks whether collection getters share mutable storage with their callers.</summary>
internal static class SnapshotRules
{
    internal static bool ExposesStorage(SyntaxNodeAnalysisContext context, PropertyDeclarationSyntax property,
        AccessorDeclarationSyntax? getter)
    {
        if ((property.ExpressionBody ?? getter?.ExpressionBody)?.Expression is { } expression)
        {
            return Shares(context, context.SemanticModel.GetOperation(expression, context.CancellationToken));
        }
        return getter?.Body is { } body && body.DescendantNodes(node =>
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
            case IConditionalOperation choice:
                return Shares(context, choice.WhenTrue, depth + 1) || Shares(context, choice.WhenFalse, depth + 1);
            case ILocalReferenceOperation local when local.Local.DeclaringSyntaxReferences.FirstOrDefault()
                ?.GetSyntax(context.CancellationToken) is VariableDeclaratorSyntax { Initializer.Value: { } value }:
                return Shares(context, context.SemanticModel.GetOperation(value, context.CancellationToken), depth + 1);
            case IFieldReferenceOperation field:
                return ContractRules.Mutable(field.Field.Type);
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
            return source is IInvocationOperation { TargetMethod.Name: "Select" }
                ? Shares(context, source, depth + 1) : Nested(source?.Type);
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
                    && (value is IParameterReferenceOperation or IPropertyReferenceOperation
                        or IArrayElementReferenceOperation || Shares(context, value, depth + 1)))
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
