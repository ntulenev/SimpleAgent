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
        if (source is ILocalReferenceOperation local && !SingleUse(context, local))
        {
            return;
        }
        var values = ReachingValues.Of(context, source).Take(2).ToArray();
        if (values.Length != 1 || values[0] is not IInvocationOperation read || read.Instance is null
            || read.Arguments.Any(arg => !arg.IsImplicit)
            || read.TargetMethod.Name is not ("ReadLineAsync" or "ReadToEndAsync")
            || read.Syntax is not InvocationExpressionSyntax syntax)
        {
            return;
        }

        // Bind a candidate at the actual call site to respect hiding, overload resolution and accessibility.
        var model = context.Compilation.GetSemanticModel(syntax.SyntaxTree);
        var token = SyntaxFactory.ParseExpression("default(global::System.Threading.CancellationToken)");
        var candidate = syntax.AddArgumentListArguments(SyntaxFactory.Argument(token));
        if (model.GetSpeculativeSymbolInfo(syntax.SpanStart, candidate, SpeculativeBindingOption.BindAsExpression)
            .Symbol is IMethodSymbol overload && TakesToken(overload)
            && Compatible(read.TargetMethod.ReturnType, overload.ReturnType))
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.ReadCancellation,
                wait.Syntax.GetLocation(), read.TargetMethod.Name));
        }
    }

    private static bool SingleUse(OperationAnalysisContext context, ILocalReferenceOperation local)
    {
        if (local.Local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(context.CancellationToken)
            is not VariableDeclaratorSyntax { Initializer: not null } declaration
            || declaration.FirstAncestorOrSelf<BlockSyntax>() is not { } scope)
        {
            return false;
        }
        var model = context.Compilation.GetSemanticModel(scope.SyntaxTree);
        return !scope.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id =>
            id.Identifier.ValueText == local.Local.Name
            && id.Span != local.Syntax.Span && SymbolEqualityComparer.Default.Equals(
                model.GetSymbolInfo(id, context.CancellationToken).Symbol, local.Local));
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
