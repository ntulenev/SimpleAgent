using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace SimpleAgent.Build;

/// <summary>Detects abandoned reader operations when the read itself supports cancellation.</summary>
internal static class ReadCancellationRules
{
    internal static void Check(OperationAnalysisContext context)
    {
        if (context.Operation is not IInvocationOperation { TargetMethod.Name: "WaitAsync", Instance: { } source } wait
            || wait.TargetMethod.ContainingType.Name != "Task"
            || wait.TargetMethod.ContainingNamespace.ToDisplayString() != "System.Threading.Tasks"
            || !TakesToken(wait.TargetMethod))
        {
            return;
        }
        var read = SingleInvocation(context, source);
        if (read is { TargetMethod.Name: "AsTask", Instance: { } pending }
            && read.TargetMethod.ContainingType.Name == "ValueTask"
            && read.TargetMethod.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks")
        {
            read = SingleInvocation(context, pending);
        }
        if (read?.Instance is null
            || read.Arguments.Any(arg => !arg.IsImplicit && !EmptyToken(arg))
            || read.TargetMethod.Name is not ("ReadLineAsync" or "ReadToEndAsync")
            || read.Syntax is not InvocationExpressionSyntax syntax)
        {
            return;
        }

        // Bind a candidate at the actual call site to respect hiding, overload resolution and accessibility.
        var model = context.Compilation.GetSemanticModel(syntax.SyntaxTree);
        var token = SyntaxFactory.ParseExpression("default(global::System.Threading.CancellationToken)");
        var candidate = syntax.WithArgumentList(SyntaxFactory.ArgumentList(
            SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(token))));
        if (model.GetSpeculativeSymbolInfo(syntax.SpanStart, candidate, SpeculativeBindingOption.BindAsExpression)
            .Symbol is IMethodSymbol overload && TakesToken(overload)
            && Compatible(read.TargetMethod.ReturnType, overload.ReturnType))
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.ReadCancellation,
                wait.Syntax.GetLocation(), read.TargetMethod.Name));
        }
    }

    private static IInvocationOperation? SingleInvocation(OperationAnalysisContext context, IOperation source)
    {
        if (source is ILocalReferenceOperation local && !SingleUse(context, local))
        {
            return null;
        }
        var values = ReachingValues.Of(context, source).Take(2).ToArray();
        return values.Length == 1 ? values[0] as IInvocationOperation : null;
    }

    private static bool EmptyToken(IArgumentOperation argument)
    {
        if (argument.Parameter?.Type.ToDisplayString() != "System.Threading.CancellationToken")
        {
            return false;
        }
        var value = argument.Value;
        while (value is IConversionOperation conversion)
        {
            value = conversion.Operand;
        }
        return value is IDefaultValueOperation or IObjectCreationOperation { Arguments.Length: 0 }
            || value is IPropertyReferenceOperation { Property.Name: "None" }
            && value.Type?.ToDisplayString() == "System.Threading.CancellationToken";
    }

    private static bool SingleUse(OperationAnalysisContext context, ILocalReferenceOperation local)
    {
        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        while (seen.Add(local.Local))
        {
            if (local.Local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(context.CancellationToken)
                is not VariableDeclaratorSyntax { Initializer: { } initializer } declaration
                || declaration.FirstAncestorOrSelf<BlockSyntax>() is not { } scope)
            {
                return false;
            }
            var model = context.Compilation.GetSemanticModel(scope.SyntaxTree);
            if (scope.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id =>
                id.Identifier.ValueText == local.Local.Name && id.Span != local.Syntax.Span
                && SymbolEqualityComparer.Default.Equals(
                    model.GetSymbolInfo(id, context.CancellationToken).Symbol, local.Local)))
            {
                return false;
            }
            var source = model.GetOperation(initializer.Value, context.CancellationToken);
            while (source is IConversionOperation conversion)
            {
                source = conversion.Operand;
            }
            if (source is not ILocalReferenceOperation previous)
            {
                return source is IInvocationOperation;
            }
            local = previous;
        }
        return false;
    }

    private static bool Compatible(ITypeSymbol original, ITypeSymbol candidate) =>
        original is INamedTypeSymbol task && candidate is INamedTypeSymbol result
        && result.Name is "Task" or "ValueTask"
        && result.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks"
        && Enumerable.SequenceEqual(task.TypeArguments, result.TypeArguments, SymbolEqualityComparer.Default);

    private static bool TakesToken(IMethodSymbol method) =>
        method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None
        && method.Parameters[0].Type.ToDisplayString() == "System.Threading.CancellationToken";
}
