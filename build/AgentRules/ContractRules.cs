using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace SimpleAgent.Build;

/// <summary>Checks method names, injected services, collection contracts and JSON field names.</summary>
internal static class ContractRules
{
    internal static void Register(CompilationStartAnalysisContext start, bool tests)
    {
        start.RegisterSyntaxNodeAction(CheckName, SyntaxKind.MethodDeclaration);
        start.RegisterSyntaxNodeAction(ctx => CheckParameter(ctx, tests), SyntaxKind.Parameter);
        if (!tests)
        {
            start.RegisterSyntaxNodeAction(CheckKeys, SyntaxKind.CompilationUnit);
            start.RegisterSyntaxNodeAction(CheckProperty, SyntaxKind.PropertyDeclaration);
        }
    }

    private static void CheckName(SyntaxNodeAnalysisContext context)
    {
        var node = (MethodDeclarationSyntax)context.Node;
        if (node.Identifier.ValueText.EndsWith("Async", StringComparison.Ordinal)
            || context.SemanticModel.GetDeclaredSymbol(node, context.CancellationToken) is not IMethodSymbol method
            || method.ReturnsVoid || method.IsOverride || !method.ExplicitInterfaceImplementations.IsEmpty
            || method.ReturnType is not INamedTypeSymbol result || !AsyncResult(result)
            || method.Name == "Main" && SymbolEqualityComparer.Default.Equals(method,
                context.Compilation.GetEntryPoint(context.CancellationToken)))
        {
            return;
        }

        foreach (var contract in method.ContainingType.AllInterfaces)
        {
            if (contract.GetMembers(method.Name).Any(member => SymbolEqualityComparer.Default.Equals(method,
                method.ContainingType.FindImplementationForInterfaceMember(member))))
            {
                return;
            }
        }
        context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.AsyncName, node.Identifier.GetLocation(),
            method.Name));
    }

    private static bool AsyncResult(INamedTypeSymbol result) => result.Name switch
    {
        "Task" or "ValueTask" => result.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks",
        "IAsyncEnumerable" => result.ContainingNamespace.ToDisplayString() == COLLECTIONS,
        _ => false
    };

    private static void CheckParameter(SyntaxNodeAnalysisContext context, bool tests)
    {
        var node = (ParameterSyntax)context.Node;
        var owner = node.Parent?.Parent;
        if (owner is not (ConstructorDeclarationSyntax or MethodDeclarationSyntax or RecordDeclarationSyntax)
            || context.SemanticModel.GetDeclaredSymbol(node, context.CancellationToken) is not IParameterSymbol arg)
        {
            return;
        }
        if (!tests && (owner is MethodDeclarationSyntax { Parent: InterfaceDeclarationSyntax }
            || owner is RecordDeclarationSyntax && arg.ContainingType.DeclaredAccessibility == Accessibility.Public
                && !arg.ContainingType.Name.EndsWith("Options", StringComparison.Ordinal)))
        {
            CheckCollection(context, arg.Type, node.Identifier);
        }
        if (owner is not ConstructorDeclarationSyntax constructor)
        {
            return;
        }

        if (arg.Type.ContainingNamespace?.ToDisplayString() is COLLECTIONS or "System.Collections")
        {
            return;
        }
        if (arg.Type is INamedTypeSymbol { TypeKind: TypeKind.Class, IsRecord: false } implementation
            && implementation.AllInterfaces.FirstOrDefault(contract => contract.Name == "I" + implementation.Name)
                is { } service)
        {
            if (!Forwarded(constructor, arg, service, context.SemanticModel))
            {
                context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.ConcreteService,
                    node.GetLocation(), service.Name));
            }
        }
        if (!tests && arg.Type.TypeKind == TypeKind.Interface && !arg.IsOptional
            && arg.NullableAnnotation != NullableAnnotation.Annotated && !DependencyRules.IsLogger(arg.Type)
            && !Forwarded(constructor, arg, arg.Type, context.SemanticModel)
            && !DependencyRules.Guarded(node, arg, context.SemanticModel))
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.RequiredService, node.GetLocation(),
                arg.Name));
        }
    }

    private static bool Forwarded(ConstructorDeclarationSyntax owner, IParameterSymbol arg, ITypeSymbol contract,
        SemanticModel model) => owner.Initializer is { } initializer && initializer.ArgumentList.Arguments.Any(a =>
            model.GetOperation(a) is Microsoft.CodeAnalysis.Operations.IArgumentOperation { Parameter: { } target }
            && (SymbolEqualityComparer.Default.Equals(target.Type, contract)
                || SymbolEqualityComparer.Default.Equals(target.Type, arg.Type))
            && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(
                a.Expression is CastExpressionSyntax cast ? cast.Expression : a.Expression).Symbol, arg));

    private static void CheckProperty(SyntaxNodeAnalysisContext context)
    {
        var node = (PropertyDeclarationSyntax)context.Node;
        if (node.AccessorList?.Accessors.Any(a => a.IsKind(SyntaxKind.GetAccessorDeclaration)
            && a.Body is null && a.ExpressionBody is null) == true
            && context.SemanticModel.GetDeclaredSymbol(node, context.CancellationToken) is IPropertySymbol property
            && (property.ContainingType.TypeKind == TypeKind.Interface
                || property.ContainingType is { IsRecord: true, DeclaredAccessibility: Accessibility.Public }
                    && !property.ContainingType.Name.EndsWith("Options", StringComparison.Ordinal)
                    && property.DeclaredAccessibility == Accessibility.Public))
        {
            CheckCollection(context, property.Type, node.Identifier);
        }
    }

    private static void CheckCollection(SyntaxNodeAnalysisContext context, ITypeSymbol type, SyntaxToken token)
    {
        if (type is IArrayTypeSymbol && token.Parent is not ParameterSyntax { Parent.Parent: MethodDeclarationSyntax }
            || type.Name is "List" or "Dictionary" or "HashSet" or "IList" or "IDictionary" or "ICollection"
                && type.ContainingNamespace.ToDisplayString() == COLLECTIONS)
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Collection, token.GetLocation()));
        }
    }

    private static void CheckKeys(SyntaxNodeAnalysisContext context)
    {
        var seen = new HashSet<(int Type, string Protocol, string Key)>();
        foreach (var call in context.Node.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is not MemberAccessExpressionSyntax access
                || access.Name.Identifier.ValueText is not ("GetProperty" or "TryGetProperty"
                    or "WriteString" or "WritePropertyName")
                || call.ArgumentList.Arguments.FirstOrDefault()?.Expression is not LiteralExpressionSyntax literal
                || !literal.IsKind(SyntaxKind.StringLiteralExpression)
                || context.SemanticModel.GetSymbolInfo(call, context.CancellationToken).Symbol
                    is not IMethodSymbol method
                || method.ContainingType.ToDisplayString() is not ("System.Text.Json.JsonElement"
                    or "System.Text.Json.Utf8JsonWriter"))
            {
                continue;
            }

            var owner = call.FirstAncestorOrSelf<TypeDeclarationSyntax>();
            string key = literal.Token.ValueText;
            if (!seen.Add((owner?.SpanStart ?? 0, method.ContainingType.Name, key)))
            {
                context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.JsonKey, literal.GetLocation(), key));
            }
        }
    }

    private const string COLLECTIONS = "System.Collections.Generic";
}
