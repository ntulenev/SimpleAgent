using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace SimpleAgent.Build;

/// <summary>Installs the solution's documentation, dependency and layout checks.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AgentRulesAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [Summary, Parameters, Layout, Configuration, Logger, MemberOrder, NamedLiteral, SingleType, InterfaceService,
            LineLength, AsyncName, RequiredService, ConcreteService, Collection, JsonKey,
            ManualService,
            ModelInfrastructure,
            DiagnosticCode, DesktopInfrastructure, ReadCancellation, PartialType];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var globals = start.Options.AnalyzerConfigOptionsProvider.GlobalOptions;
            bool tests = globals.TryGetValue("build_property.IsTestProject", out string? flag)
                && bool.TryParse(flag, out bool enabled) && enabled;
            if (!tests)
            {
                start.RegisterOperationAction(DiagnosticCodeRules.Check, OperationKind.Argument,
                    OperationKind.SimpleAssignment, OperationKind.PropertyInitializer, OperationKind.FieldInitializer);
                DocumentationRules.Register(start);
                start.RegisterSyntaxNodeAction(CheckLiteral, SyntaxKind.NumericLiteralExpression,
                    SyntaxKind.CharacterLiteralExpression);
                start.RegisterSyntaxNodeAction(CheckSettingKey, SyntaxKind.ElementAccessExpression);
                start.RegisterOperationAction(CheckSectionName, OperationKind.Invocation);
                start.RegisterOperationAction(CheckMetadataKey, OperationKind.Argument);
            }
            start.RegisterOperationAction(ctx => CheckDeadline(ctx, tests), OperationKind.Argument);

            start.RegisterSyntaxTreeAction(ctx => CheckLineLength(ctx, tests));
            start.RegisterSyntaxTreeAction(CheckTypeCount);
            start.RegisterSyntaxNodeAction(CheckOrder, SyntaxKind.ClassDeclaration, SyntaxKind.StructDeclaration,
                SyntaxKind.RecordDeclaration, SyntaxKind.RecordStructDeclaration, SyntaxKind.InterfaceDeclaration);
            start.RegisterOperationAction(ReadCancellationRules.Check, OperationKind.Invocation);
            InfrastructureRules.Register(start, tests);
            DependencyRules.Register(start, tests);
            ContractRules.Register(start, tests);
        });
    }

    private static void CheckLineLength(SyntaxTreeAnalysisContext context, bool tests)
    {
        var tree = context.Tree;
        var options = context.Options.AnalyzerConfigOptionsProvider.GetOptions(tree);
        int limit = options.TryGetValue("max_line_length", out string? value)
            && int.TryParse(value, out int width) && width > 0 ? width : DEFAULT_WIDTH;
        foreach (var line in tree.GetText(context.CancellationToken).Lines)
        {
            if (line.Span.Length <= limit)
            {
                continue;
            }

            var excess = TextSpan.FromBounds(line.Start + limit, line.End);
            var trivia = tree.GetRoot(context.CancellationToken).FindTrivia(excess.Start);
            var location = Location.Create(tree, excess);
            context.ReportDiagnostic(!tests && trivia.GetStructure() is DocumentationCommentTriviaSyntax
                ? Diagnostic.Create(Layout, location)
                : Diagnostic.Create(LineLength, location, limit));
        }
    }

    private static void CheckTypeCount(SyntaxTreeAnalysisContext context)
    {
        bool declared = false;
        var root = context.Tree.GetRoot(context.CancellationToken);
        foreach (var node in root.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax
            or TypeDeclarationSyntax))
        {
            var name = node switch
            {
                BaseTypeDeclarationSyntax type => type.Identifier,
                DelegateDeclarationSyntax callback => callback.Identifier,
                _ => default
            };
            if (name.IsKind(SyntaxKind.None))
            {
                continue;
            }

            if (declared)
            {
                context.ReportDiagnostic(Diagnostic.Create(SingleType, name.GetLocation(), name.ValueText));
            }

            declared = true;
        }
    }

    private static bool Generated(SyntaxTree tree, CancellationToken token) =>
        tree.FilePath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
        || tree.FilePath.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase)
        || tree.GetRoot(token).GetLeadingTrivia().ToFullString()
            .IndexOf("<auto-generated", StringComparison.OrdinalIgnoreCase) >= 0;

    private static void CheckOrder(SyntaxNodeAnalysisContext context)
    {
        var declaration = (TypeDeclarationSyntax)context.Node;
        if (declaration.Modifiers.Any(SyntaxKind.PartialKeyword)
            && context.SemanticModel.GetDeclaredSymbol(declaration, context.CancellationToken) is { } symbol
            && !symbol.DeclaringSyntaxReferences.Any(part => Generated(part.SyntaxTree, context.CancellationToken)))
        {
            context.ReportDiagnostic(Diagnostic.Create(PartialType, declaration.Identifier.GetLocation()));
        }
        bool sawField = false;
        foreach (var member in ((TypeDeclarationSyntax)context.Node).Members)
        {
            if (member is FieldDeclarationSyntax)
            {
                sawField = true;
            }
            else if (sawField && member is BaseMethodDeclarationSyntax or BasePropertyDeclarationSyntax)
            {
                context.ReportDiagnostic(Diagnostic.Create(MemberOrder, member.GetFirstToken().GetLocation()));
            }
        }
    }

    private static void CheckMetadataKey(OperationAnalysisContext context)
    {
        var argument = (IArgumentOperation)context.Operation;
        if (argument.Value is not ILiteralOperation { ConstantValue.Value: string } literal
            || argument.Parameter?.Name != "key")
        {
            return;
        }
        var receiver = argument.Parent switch
        {
            IInvocationOperation call => call.Instance?.Type,
            IPropertyReferenceOperation property => property.Instance?.Type,
            _ => null
        };
        if (receiver?.Name == "AdditionalPropertiesDictionary"
            && receiver.ContainingNamespace.ToDisplayString() == "Microsoft.Extensions.AI")
        {
            context.ReportDiagnostic(Diagnostic.Create(NamedLiteral, literal.Syntax.GetLocation()));
        }
    }

    private static void CheckDeadline(OperationAnalysisContext context, bool tests)
    {
        var argument = (IArgumentOperation)context.Operation;
        if (argument.IsImplicit)
        {
            return;
        }

        bool deadline = argument.Parent switch
        {
            IInvocationOperation { TargetMethod.Name: "Delay" } delay =>
                delay.TargetMethod.ContainingType.ToDisplayString() == "System.Threading.Tasks.Task",
            _ when !tests => false,
            IInvocationOperation { TargetMethod.Name: "WaitAsync" } => argument.Parameter?.Name == "timeout",
            IInvocationOperation { TargetMethod.Name: "CancelAfter" } call =>
                call.TargetMethod.ContainingType.ToDisplayString() == CANCELLATION_SOURCE,
            IObjectCreationOperation creation => creation.Type?.ToDisplayString() == CANCELLATION_SOURCE,
            _ => false
        };
        if (deadline && (argument.Value is ILiteralOperation { ConstantValue.Value: int }
            || argument.Value is IInvocationOperation duration
            && duration.TargetMethod.ContainingType.ToDisplayString() == "System.TimeSpan"
            && duration.Arguments.Any(a => !a.IsImplicit && a.Value.Syntax is LiteralExpressionSyntax)))
        {
            context.ReportDiagnostic(Diagnostic.Create(NamedLiteral, argument.Value.Syntax.GetLocation()));
        }
    }

    private static void CheckLiteral(SyntaxNodeAnalysisContext context)
    {
        var literal = (LiteralExpressionSyntax)context.Node;
        if (literal.IsKind(SyntaxKind.NumericLiteralExpression) && literal.Token.ValueText is "0" or "1")
        {
            return;
        }

        // A named field can define a limit. A comparison still needs a named limit, even in a local initializer.
        SyntaxNode? parent = literal.Parent;
        while (parent is ParenthesizedExpressionSyntax || parent is PrefixUnaryExpressionSyntax prefix
            && prefix.Kind() is SyntaxKind.UnaryMinusExpression or SyntaxKind.UnaryPlusExpression)
        {
            parent = parent.Parent;
        }

        bool limit = parent is RelationalPatternSyntax or ConstantPatternSyntax or CaseSwitchLabelSyntax
            || parent.IsKind(SyntaxKind.IndexExpression)
            || parent is AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax initializer }
                && initializer.IsKind(SyntaxKind.ObjectInitializerExpression);
        if (!limit && parent is not (BinaryExpressionSyntax or ArgumentSyntax or CastExpressionSyntax
            or ReturnStatementSyntax or ArrowExpressionClauseSyntax or SwitchExpressionArmSyntax
            or ConditionalExpressionSyntax or YieldStatementSyntax or LambdaExpressionSyntax))
        {
            return;
        }

        foreach (var ancestor in literal.Ancestors())
        {
            limit |= ancestor is BinaryExpressionSyntax comparison && IsComparison(comparison.Kind());
            if (ancestor is AttributeSyntax or FieldDeclarationSyntax or ParameterSyntax
                || ancestor is EqualsValueClauseSyntax && !limit)
            {
                return;
            }

            if (ancestor is MemberDeclarationSyntax or AnonymousFunctionExpressionSyntax)
            {
                break;
            }
        }

        context.ReportDiagnostic(Diagnostic.Create(NamedLiteral, literal.GetLocation()));
    }

    private static bool IsComparison(SyntaxKind kind) => kind is SyntaxKind.LessThanExpression
        or SyntaxKind.LessThanOrEqualExpression or SyntaxKind.GreaterThanExpression
        or SyntaxKind.GreaterThanOrEqualExpression or SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression;

    private static void CheckSectionName(OperationAnalysisContext context)
    {
        var call = (IInvocationOperation)context.Operation;
        var method = call.TargetMethod;
        if (method.Name is not ("GetSection" or "GetRequiredSection" or "BindConfiguration" or "GetValue"))
        {
            return;
        }

        if (method.ContainingNamespace.ToDisplayString() is not ("Microsoft.Extensions.Configuration"
            or "Microsoft.Extensions.DependencyInjection"))
        {
            return;
        }

        foreach (var argument in call.Arguments)
        {
            if ((method.Name != "GetValue" || argument.Parameter?.Name == "key")
                && argument.Value is ILiteralOperation { ConstantValue.Value: string } literal)
            {
                context.ReportDiagnostic(Diagnostic.Create(NamedLiteral, literal.Syntax.GetLocation()));
            }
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

    private const int DEFAULT_WIDTH = 120;
    private const string CANCELLATION_SOURCE = "System.Threading.CancellationTokenSource";
    internal static readonly DiagnosticDescriptor PartialType = Rule("SAG016", "Reserve partial for generated code",
        "Remove partial unless a generator or XAML supplies another declaration");
    internal static readonly DiagnosticDescriptor AsyncName = Rule("SAG011", "Suffix asynchronous operations",
        "Append Async to the asynchronous method '{0}'");
    internal static readonly DiagnosticDescriptor RequiredService = Rule("SAG012", "Guard required arguments",
        "Call ArgumentNullException.ThrowIfNull on '{0}' before use");
    internal static readonly DiagnosticDescriptor ConcreteService = Rule("SAG013", "Inject the service contract",
        "Accept the implemented service contract '{0}' in the constructor");
    internal static readonly DiagnosticDescriptor ManualService = Rule("SAG017",
        "Use the registered service",
        "Resolve the registered service through {0} or its factory");
    internal static readonly DiagnosticDescriptor ModelInfrastructure = Rule("SAG018",
        "Keep infrastructure outside models",
        "Move {0} access to an adapter");
    internal static readonly DiagnosticDescriptor DesktopInfrastructure = Rule("SAG020",
        "Keep I/O out of desktop view models",
        "Move {0} access behind a desktop adapter");
    internal static readonly DiagnosticDescriptor ReadCancellation = Rule("SAG021",
        "Cancel the underlying asynchronous read",
        "Pass the cancellation token directly to {0} instead of cancelling only the wait");
    internal static readonly DiagnosticDescriptor DiagnosticCode = Rule("SAG019",
        "Name diagnostic codes",
        "Use a named constant for the diagnostic code {0}");
    internal static readonly DiagnosticDescriptor Collection = Rule("SAG014", "Narrow mutable collection contracts",
        "Use a read-only collection contract or store an immutable snapshot");
    internal static readonly DiagnosticDescriptor JsonKey = Rule("SAG015", "Name protocol fields",
        "Give the JSON field '{0}' a name in this protocol");
    internal static readonly DiagnosticDescriptor LineLength = Rule("SAG010", "Wrap long C# lines",
        "Wrap this line to fit the configured limit of {0} characters");
    internal static readonly DiagnosticDescriptor InterfaceService = Rule("SAG009", "Use an interface for services",
        "Register and resolve an interface instead of '{0}'");
    internal static readonly DiagnosticDescriptor SingleType = Rule("SAG008", "Declare one type per file",
        "Move '{0}' into a separate file");
    internal static readonly DiagnosticDescriptor Summary = Rule("SAG001", "Document the declaration",
        "Add a meaningful summary or inherit an existing contract for '{0}'");
    internal static readonly DiagnosticDescriptor Parameters = Rule("SAG002", "Document each parameter",
        "Add one nonempty param element for '{0}' using its declared name");
    internal static readonly DiagnosticDescriptor Layout = Rule("SAG003", "Align and wrap XML documentation",
        "Align XML comments, respect max_line_length and place multiline element tags on separate lines");
    internal static readonly DiagnosticDescriptor Configuration = Rule("SAG004", "Bind configuration at composition",
        "Use composition for configuration and options resolution, require IOptions<T> and validate at startup");
    internal static readonly DiagnosticDescriptor Logger = Rule("SAG005", "Require a configured logger",
        "Use a required logger, guard it with ArgumentNullException.ThrowIfNull before work, and avoid null loggers");
    internal static readonly DiagnosticDescriptor MemberOrder = Rule("SAG006", "Place fields last",
        "Place constructors, methods and properties before fields and constants");
    internal static readonly DiagnosticDescriptor NamedLiteral = Rule("SAG007", "Name a behavioral literal",
        "Give this literal a name describing its role");
}
