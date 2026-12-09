using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace SimpleAgent.Build;

/// <summary>Installs the solution's documentation, dependency and layout checks.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AgentRulesAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [Summary, Parameters, Layout, Configuration, Logger, MemberOrder, NamedLiteral];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var globals = start.Options.AnalyzerConfigOptionsProvider.GlobalOptions;
            bool tests = globals.TryGetValue("build_property.IsTestProject", out string? flag)
                && bool.TryParse(flag, out bool enabled) && enabled;
            if (!tests)
            {
                DocumentationRules.Register(start);
                start.RegisterSyntaxNodeAction(CheckLiteral, SyntaxKind.NumericLiteralExpression,
                    SyntaxKind.CharacterLiteralExpression);
                start.RegisterSyntaxNodeAction(CheckSettingKey, SyntaxKind.ElementAccessExpression);
            }

            start.RegisterSyntaxNodeAction(CheckOrder, SyntaxKind.ClassDeclaration, SyntaxKind.StructDeclaration,
                SyntaxKind.RecordDeclaration, SyntaxKind.RecordStructDeclaration, SyntaxKind.InterfaceDeclaration);
            DependencyRules.Register(start, tests);
        });
    }

    private static void CheckOrder(SyntaxNodeAnalysisContext context)
    {
        bool sawField = false;
        foreach (var member in ((TypeDeclarationSyntax)context.Node).Members)
        {
            if (member is FieldDeclarationSyntax)
            {
                sawField = true;
            }
            else if (sawField && member is BaseMethodDeclarationSyntax)
            {
                context.ReportDiagnostic(Diagnostic.Create(MemberOrder, member.GetFirstToken().GetLocation()));
            }
        }
    }

    private static void CheckLiteral(SyntaxNodeAnalysisContext context)
    {
        var literal = (LiteralExpressionSyntax)context.Node;
        if (literal.IsKind(SyntaxKind.NumericLiteralExpression) && literal.Token.ValueText is "0" or "1")
        {
            return;
        }

        // Focus on literals used in behavior. Named initializers, patterns and attributes express context.
        if (literal.Parent is BinaryExpressionSyntax or ArgumentSyntax or CastExpressionSyntax
            && !literal.Ancestors().TakeWhile(n => n is not MemberDeclarationSyntax)
                .Any(n => n is EqualsValueClauseSyntax or AttributeSyntax))
        {
            context.ReportDiagnostic(Diagnostic.Create(NamedLiteral, literal.GetLocation()));
        }
    }

    private static void CheckSettingKey(SyntaxNodeAnalysisContext context)
    {
        var access = (ElementAccessExpressionSyntax)context.Node;
        var symbol = context.SemanticModel.GetSymbolInfo(access).Symbol;
        if (symbol?.ContainingNamespace.ToDisplayString() == "Microsoft.Extensions.Configuration"
            && access.ArgumentList.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax literal)
        {
            context.ReportDiagnostic(Diagnostic.Create(NamedLiteral, literal.GetLocation()));
        }
    }

    private static DiagnosticDescriptor Rule(string id, string title, string message) =>
        new(id, title, message, "Repository", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor Summary = Rule("SAG001", "Document the declaration",
        "Add a meaningful summary or inherit an existing contract for '{0}'");
    internal static readonly DiagnosticDescriptor Parameters = Rule("SAG002", "Document each parameter",
        "Add one nonempty param element for '{0}' using its declared name");
    internal static readonly DiagnosticDescriptor Layout = Rule("SAG003", "Align and wrap XML documentation",
        "Align XML comments, respect max_line_length and place multiline element tags on separate lines");
    internal static readonly DiagnosticDescriptor Configuration = Rule("SAG004", "Bind configuration at composition",
        "Access raw configuration in Hosting/Composition.cs and inject typed options in services");
    internal static readonly DiagnosticDescriptor Logger = Rule("SAG005", "Require a configured logger",
        "Use a required logger, guard it with ArgumentNullException.ThrowIfNull before work, and avoid null loggers");
    internal static readonly DiagnosticDescriptor MemberOrder = Rule("SAG006", "Place fields last",
        "Place constructors and methods before fields and constants");
    internal static readonly DiagnosticDescriptor NamedLiteral = Rule("SAG007", "Name a behavioral literal",
        "Give this literal a name describing its role");
}
