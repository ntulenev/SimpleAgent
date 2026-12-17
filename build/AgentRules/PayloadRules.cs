using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace SimpleAgent.Build;

/// <summary>Finds dictionary keys written to JSON payloads in the same source file.</summary>
internal static class PayloadRules
{
    internal static void Check(SyntaxNodeAnalysisContext context)
    {
        var payloads = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var model = context.SemanticModel;
        var token = context.CancellationToken;
        foreach (var call in context.Node.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is not MemberAccessExpressionSyntax member
                || member.Name.Identifier.ValueText is not
                    ("Serialize" or "SerializeToUtf8Bytes" or "FromObjectAsJson" or "CallAsync")
                || model.GetSymbolInfo(call, token).Symbol is not IMethodSymbol method
                || !SerializesPayload(method))
            {
                continue;
            }

            foreach (var argument in call.ArgumentList.Arguments)
            {
                Track(argument.Expression, model, payloads, token);
            }
        }
        if (payloads.Count == 0)
        {
            return;
        }

        foreach (var assignment in context.Node.DescendantNodes().OfType<AssignmentExpressionSyntax>())
        {
            var owner = assignment.Left switch
            {
                ElementAccessExpressionSyntax access => model.GetSymbolInfo(access.Expression, token).Symbol,
                ImplicitElementAccessSyntax => InitializerOwner(assignment, model, token),
                _ => null
            };
            if (owner is null || !payloads.Contains(owner)
                || assignment.Left.ChildNodes().OfType<BracketedArgumentListSyntax>().FirstOrDefault()
                    ?.Arguments.FirstOrDefault()?.Expression is not LiteralExpressionSyntax key
                || !key.IsKind(SyntaxKind.StringLiteralExpression))
            {
                continue;
            }
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.JsonKey, key.GetLocation(),
                key.Token.ValueText));
        }
    }

    private static bool SerializesPayload(IMethodSymbol method) =>
        method.Name == "CallAsync"
            ? method.ContainingType.ToDisplayString() == "SimpleAgent.Hosting.CodexProtocol"
            : method.ContainingType.ToDisplayString() is "System.Text.Json.JsonSerializer" or "System.BinaryData";

    private static ISymbol? InitializerOwner(SyntaxNode assignment, SemanticModel model, CancellationToken token)
    {
        var creation = assignment.FirstAncestorOrSelf<BaseObjectCreationExpressionSyntax>();
        return creation?.Parent?.Parent is VariableDeclaratorSyntax variable
            ? model.GetDeclaredSymbol(variable, token) : null;
    }

    private static void Track(ExpressionSyntax value, SemanticModel model, HashSet<ISymbol> payloads,
        CancellationToken token)
    {
        if (model.GetTypeInfo(value, token).Type is not INamedTypeSymbol
            { Name: "Dictionary" or "IDictionary", Arity: DICTIONARY_ARITY } type
            || type.ContainingNamespace.ToDisplayString() != "System.Collections.Generic"
            || type.TypeArguments[0].SpecialType != SpecialType.System_String
            || model.GetSymbolInfo(value, token).Symbol is not { } symbol || !payloads.Add(symbol))
        {
            return;
        }
        if (symbol is IMethodSymbol method && method.DeclaringSyntaxReferences.FirstOrDefault() is { } reference
            && reference.SyntaxTree == value.SyntaxTree && reference.GetSyntax(token) is MethodDeclarationSyntax source)
        {
            foreach (var result in source.DescendantNodes().OfType<ReturnStatementSyntax>())
            {
                if (result.Expression is IdentifierNameSyntax name)
                {
                    Track(name, model, payloads, token);
                }
            }
        }
    }

    private const int DICTIONARY_ARITY = 2;
}
