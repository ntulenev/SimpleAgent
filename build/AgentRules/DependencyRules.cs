using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace SimpleAgent.Build;

/// <summary>Enforces composition boundaries and non-null logger dependencies.</summary>
internal static class DependencyRules
{
    internal static void Register(CompilationStartAnalysisContext start, bool tests)
    {
        start.RegisterSyntaxNodeAction(CheckAccess, SyntaxKind.IdentifierName, SyntaxKind.GenericName);
        start.RegisterSyntaxNodeAction(CheckLogger, SyntaxKind.Parameter);
        start.RegisterOperationAction(ctx => CheckConstruction(ctx, tests), OperationKind.ObjectCreation);
    }

    private static void CheckConstruction(OperationAnalysisContext context, bool tests)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        foreach (var argument in creation.Arguments)
        {
            if (argument.Parameter is null || !IsLogger(argument.Parameter.Type))
            {
                continue;
            }

            var value = argument.Value;
            while (value is IConversionOperation conversion)
            {
                value = conversion.Operand;
            }

            if (tests ? value.ConstantValue is { HasValue: true, Value: null } : !IsResolvedLogger(value))
            {
                context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Logger, argument.Syntax.GetLocation()));
            }
        }
    }

    private static bool IsResolvedLogger(IOperation value)
    {
        if (value is ILocalReferenceOperation local && local.Local.DeclaringSyntaxReferences.FirstOrDefault()
            ?.GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: { } initializer })
        {
            return value.SemanticModel?.GetSymbolInfo(initializer).Symbol is IMethodSymbol method
                && IsRequiredService(method);
        }

        return value is IInvocationOperation invocation && IsRequiredService(invocation.TargetMethod);
    }

    private static bool IsRequiredService(IMethodSymbol method) =>
        method.Name == "GetRequiredService" && method.ContainingType.ToDisplayString()
            == "Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions";

    private static void CheckAccess(SyntaxNodeAnalysisContext context)
    {
        var name = (SimpleNameSyntax)context.Node;
        var symbol = context.SemanticModel.GetSymbolInfo(name, context.CancellationToken).Symbol;
        var type = symbol as INamedTypeSymbol ?? symbol?.ContainingType;
        if (type is null)
        {
            return;
        }

        string ns = type.ContainingNamespace.ToDisplayString();
        if (ns == "Microsoft.Extensions.Logging.Abstractions" && type.Name is "NullLogger" or "NullLoggerFactory"
            || symbol is IMethodSymbol { Name: "GetService", Arity: 1 } method && IsLogger(method.TypeArguments[0]))
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Logger, name.GetLocation()));
        }

        if (ns == "Microsoft.Extensions.Configuration" || symbol is IPropertySymbol property
            && property.Type.ContainingNamespace?.ToDisplayString() == "Microsoft.Extensions.Configuration"
            || ns == "System" && type.Name == "Environment" && symbol?.Name == "GetEnvironmentVariable")
        {
            var globals = context.Options.AnalyzerConfigOptionsProvider.GlobalOptions;
            if (!globals.TryGetValue("build_property.MSBuildProjectDirectory", out string? root)
                || !string.Equals(Path.GetFullPath(name.SyntaxTree.FilePath),
                    Path.Combine(root, "Hosting", "Composition.cs"), _pathComparison))
            {
                context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Configuration, name.GetLocation()));
            }
        }
    }

    private static bool IsLogger(ITypeSymbol type) =>
        type.Name == "ILogger" && type.ContainingNamespace.ToDisplayString() == "Microsoft.Extensions.Logging";

    private static void CheckLogger(SyntaxNodeAnalysisContext context)
    {
        var parameter = (ParameterSyntax)context.Node;
        var model = context.SemanticModel;
        var symbol = model.GetDeclaredSymbol(parameter, context.CancellationToken);
        if (symbol is not IParameterSymbol arg || !IsLogger(arg.Type))
        {
            return;
        }

        if (arg.IsOptional || arg.NullableAnnotation == NullableAnnotation.Annotated || !Guarded(parameter, arg, model))
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Logger, parameter.GetLocation()));
        }
    }

    private static bool Guarded(ParameterSyntax parameter, IParameterSymbol arg, SemanticModel model)
    {
        SyntaxNode? owner = parameter.Parent?.Parent;
        if (owner is ConstructorDeclarationSyntax { Initializer: { } initializer }
            && initializer.ArgumentList.Arguments.Any(a =>
                model.GetOperation(a) is IArgumentOperation { Parameter: { } target } && IsLogger(target.Type) &&
                SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(a.Expression).Symbol, arg)))
        {
            return true;
        }

        if (owner is BaseMethodDeclarationSyntax { Body: null, ExpressionBody: null }
            || owner is DelegateDeclarationSyntax)
        {
            return true;
        }

        if (owner is BaseMethodDeclarationSyntax { ExpressionBody.Expression: InvocationExpressionSyntax expression })
        {
            return IsNullGuard(expression, model) && GuardsParameter(expression, arg, model);
        }

        var body = owner?.ChildNodes().OfType<BlockSyntax>().FirstOrDefault();
        if (body is null)
        {
            return false;
        }

        foreach (StatementSyntax statement in body.Statements)
        {
            if (statement is not ExpressionStatementSyntax { Expression: InvocationExpressionSyntax invocation }
                || !IsNullGuard(invocation, model))
            {
                break;
            }

            if (GuardsParameter(invocation, arg, model))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNullGuard(InvocationExpressionSyntax invocation, SemanticModel model) =>
        model.GetSymbolInfo(invocation).Symbol is IMethodSymbol { Name: "ThrowIfNull" } method
        && method.ContainingType.ToDisplayString() == "System.ArgumentNullException";

    private static bool GuardsParameter(InvocationExpressionSyntax invocation, IParameterSymbol arg,
        SemanticModel model) => model.GetOperation(invocation) is IInvocationOperation operation &&
        operation.Arguments.Any(argument => argument.Parameter?.Ordinal == 0 &&
            argument.Value is IConversionOperation { Operand: IParameterReferenceOperation reference } &&
            SymbolEqualityComparer.Default.Equals(reference.Parameter, arg));

    private static readonly StringComparison _pathComparison = Path.DirectorySeparatorChar == '\\'
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
