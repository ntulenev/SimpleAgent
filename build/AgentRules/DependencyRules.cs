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
        if (!tests)
        {
            start.RegisterOperationAction(CheckOptionsAccess, OperationKind.Invocation);
            start.RegisterSyntaxNodeAction(CheckOptionsParameter, SyntaxKind.Parameter);
        }
        start.RegisterSyntaxNodeAction(CheckAccess, SyntaxKind.IdentifierName, SyntaxKind.GenericName);
        start.RegisterSyntaxNodeAction(CheckLogger, SyntaxKind.Parameter);
        start.RegisterOperationAction(ctx => CheckDependencyArgument(ctx, tests), OperationKind.Argument);
        start.RegisterOperationAction(CheckDescriptor, OperationKind.ObjectCreation);
        start.RegisterOperationAction(CheckService, OperationKind.Invocation);
    }

    private static bool IsOptions(ITypeSymbol type) => type is INamedTypeSymbol
    { Name: "IOptions" or "IOptionsMonitor" or "IOptionsSnapshot", Arity: 1 }
        && type.ContainingNamespace.ToDisplayString() == "Microsoft.Extensions.Options";

    private static void CheckOptionsParameter(SyntaxNodeAnalysisContext context)
    {
        if (context.SemanticModel.GetDeclaredSymbol((ParameterSyntax)context.Node, context.CancellationToken)
            is IParameterSymbol parameter && IsOptions(parameter.Type)
            && (parameter.Type.Name != "IOptions" || parameter.IsOptional
                || parameter.NullableAnnotation == NullableAnnotation.Annotated))
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Configuration, context.Node.GetLocation()));
        }
    }

    private static void CheckOptionsAccess(OperationAnalysisContext context)
    {
        var call = (IInvocationOperation)context.Operation;
        var method = call.TargetMethod;
        if (!method.Name.StartsWith("Get", StringComparison.Ordinal) || !IsServiceOperation(method)
            || !RequestedTypes(context, method.TypeArguments.FirstOrDefault(), call.Arguments).Any(IsOptions)
            || IsComposition(context.Options, context.ContainingSymbol, call.Syntax.SyntaxTree))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Configuration, call.Syntax.GetLocation()));
    }

    private static void CheckDescriptor(OperationAnalysisContext context)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        if (creation.Type is INamedTypeSymbol type && IsServiceDescriptor(type))
        {
            CheckServiceType(context, null, creation.Arguments);
        }
    }

    private static bool IsServiceDescriptor(INamedTypeSymbol type) =>
        type.Name == "ServiceDescriptor" && type.ContainingNamespace.ToDisplayString() == DI_NAMESPACE;

    private static void CheckService(OperationAnalysisContext context)
    {
        var call = (IInvocationOperation)context.Operation;
        var method = call.TargetMethod;
        if (!IsServiceDescriptor(method.ContainingType) && !IsServiceOperation(method))
        {
            return;
        }

        var generic = method.TypeArguments.FirstOrDefault();
        if (method.Name is "GetService" or "GetKeyedService"
            && RequestedTypes(context, generic, call.Arguments).Any(IsLogger))
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Logger, call.Syntax.GetLocation()));
        }

        CheckServiceType(context, generic, call.Arguments);
    }

    internal static bool IsServiceOperation(IMethodSymbol method)
    {
        if (method.Name is not ("AddScoped" or "AddTransient" or "AddSingleton" or "AddKeyedScoped"
            or "AddKeyedTransient" or "AddKeyedSingleton" or "TryAddScoped" or "TryAddSingleton" or "TryAddTransient"
            or "TryAddKeyedScoped" or "TryAddKeyedSingleton" or "TryAddKeyedTransient"
            or "GetService" or "GetServices" or "GetRequiredService" or "GetKeyedService" or "GetKeyedServices"
            or "GetRequiredKeyedService" or "AddHttpClient"))
        {
            return false;
        }

        return method.ContainingNamespace.ToDisplayString() is DI_NAMESPACE or DI_EXTENSIONS_NAMESPACE
            || method.ContainingType.ToDisplayString() == "System.IServiceProvider";
    }

    private static IEnumerable<ITypeSymbol> RequestedTypes(OperationAnalysisContext context, ITypeSymbol? generic,
        IEnumerable<IArgumentOperation> arguments)
    {
        if (generic is not null)
        {
            return [generic];
        }
        var value = arguments.FirstOrDefault(a => a.Parameter?.Name == "serviceType")?.Value;
        return value is null ? [] : ReachingValues.Of(context, value).OfType<ITypeOfOperation>()
            .Select(operation => operation.TypeOperand).OfType<ITypeSymbol>();
    }

    private static void CheckServiceType(OperationAnalysisContext context, ITypeSymbol? generic,
        IEnumerable<IArgumentOperation> arguments)
    {
        var service = RequestedTypes(context, generic, arguments)
            .FirstOrDefault(type => type.TypeKind is TypeKind.Class or TypeKind.Struct);
        if (service is { TypeKind: TypeKind.Class or TypeKind.Struct })
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.InterfaceService,
                context.Operation.Syntax.GetLocation(), service.Name));
        }
    }

    private static void CheckDependencyArgument(OperationAnalysisContext context, bool tests)
    {
        var argument = (IArgumentOperation)context.Operation;
        if (argument.Parameter is not { } parameter)
        {
            return;
        }

        bool logger = IsLogger(parameter.Type);
        if (!logger && (tests || argument.ArgumentKind == ArgumentKind.DefaultValue || !IsOptions(parameter.Type)))
        {
            return;
        }

        var value = argument.Value;
        while (value is IConversionOperation conversion)
        {
            value = conversion.Operand;
        }

        if (value.ConstantValue is { HasValue: true, Value: null }
            || logger && !tests && argument.Parent is IObjectCreationOperation
                && !ReachingValues.Of(context, value).All(IsResolvedLogger))
        {
            var rule = logger ? AgentRulesAnalyzer.Logger : AgentRulesAnalyzer.Configuration;
            context.ReportDiagnostic(Diagnostic.Create(rule, argument.Syntax.GetLocation()));
        }
    }

    private static bool IsResolvedLogger(IOperation value)
    {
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
        if (ns == "Microsoft.Extensions.Logging.Abstractions" && type.Name is "NullLogger" or "NullLoggerFactory")
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Logger, name.GetLocation()));
        }

        if (ns == "Microsoft.Extensions.Configuration" || symbol is IPropertySymbol property
            && property.Type.ContainingNamespace?.ToDisplayString() == "Microsoft.Extensions.Configuration"
            || ns == DI_NAMESPACE && symbol?.Name == "BindConfiguration"
            || ns == "System" && type.Name == "Environment"
                && symbol?.Name is "GetEnvironmentVariable" or "GetEnvironmentVariables"
                    or "ExpandEnvironmentVariables")
        {
            if (!IsComposition(context.Options, context.ContainingSymbol, name.SyntaxTree))
            {
                context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Configuration, name.GetLocation()));
            }
        }
    }

    internal static bool IsComposition(AnalyzerOptions options, ISymbol? symbol, SyntaxTree tree)
    {
        var globals = options.AnalyzerConfigOptionsProvider.GlobalOptions;
        return globals.TryGetValue("build_property.AgentCompositionType", out string? allowedType)
            && symbol?.ContainingType?.ToDisplayString() == allowedType
            && globals.TryGetValue("build_property.MSBuildProjectDirectory", out string? root)
            && string.Equals(Path.GetFullPath(tree.FilePath),
                Path.Combine(root, "Hosting", "Composition.cs"), _pathComparison);
    }

    internal static bool IsLogger(ITypeSymbol type) =>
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

    internal static bool Guarded(ParameterSyntax parameter, IParameterSymbol arg, SemanticModel model)
    {
        SyntaxNode? owner = parameter.Parent?.Parent;
        if (owner is ConstructorDeclarationSyntax { Initializer: { } initializer })
        {
            bool forwarded = false;
            foreach (var syntax in initializer.ArgumentList.Arguments)
            {
                if (model.GetOperation(syntax) is not IArgumentOperation argument)
                {
                    return false;
                }
                if (arg.Type.TypeKind == TypeKind.Delegate && ForwardsDelegate(argument, arg, model))
                {
                    forwarded = true;
                    continue;
                }
                if (argument.Parameter is { } target && IsLogger(target.Type)
                    && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(syntax.Expression).Symbol, arg))
                {
                    forwarded = true;
                    continue;
                }
                if (!argument.Value.ConstantValue.HasValue
                    && argument.Value.DescendantsAndSelf().OfType<IParameterReferenceOperation>()
                        .Any(reference => SymbolEqualityComparer.Default.Equals(reference.Parameter, arg)))
                {
                    return false;
                }
            }
            if (forwarded)
            {
                return true;
            }
        }

        if (owner is BaseMethodDeclarationSyntax { Body: null, ExpressionBody: null }
            || owner is DelegateDeclarationSyntax)
        {
            return true;
        }

        if (owner is BaseMethodDeclarationSyntax { ExpressionBody.Expression: InvocationExpressionSyntax expression })
        {
            return IsNullGuard(expression, model) && SafeArguments(expression, arg, model)
                && GuardsParameter(expression, arg, model);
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

            if (!SafeArguments(invocation, arg, model))
            {
                return false;
            }
            if (GuardsParameter(invocation, arg, model))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ForwardsDelegate(IArgumentOperation argument, IParameterSymbol arg, SemanticModel model)
    {
        if (argument is { Value: IParameterReferenceOperation reference, Parameter: { } target }
            && !target.IsOptional && target.NullableAnnotation != NullableAnnotation.Annotated
            && SymbolEqualityComparer.Default.Equals(reference.Parameter, arg)
            && SymbolEqualityComparer.Default.Equals(target.Type, arg.Type))
        {
            return true;
        }

        // Adapting a callback in a constructor initializer must check it before returning a closure.
        if (argument.Value is not IInvocationOperation { TargetMethod.IsStatic: true, Arguments.Length: 1 } call
            || call.Arguments[0] is not { Value: IParameterReferenceOperation input, Parameter: { } parameter }
            || !SymbolEqualityComparer.Default.Equals(input.Parameter, arg)
            || parameter.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not ParameterSyntax syntax
            || syntax.Parent?.Parent is not MethodDeclarationSyntax
            || !model.Compilation.ContainsSyntaxTree(syntax.SyntaxTree))
        {
            return false;
        }
        var adapter = model.Compilation.GetSemanticModel(syntax.SyntaxTree);
        return adapter.GetDeclaredSymbol(syntax) is IParameterSymbol declared && Guarded(syntax, declared, adapter);
    }

    private static bool SafeArguments(InvocationExpressionSyntax invocation, IParameterSymbol arg,
        SemanticModel model)
    {
        if (model.GetOperation(invocation) is not IInvocationOperation call)
        {
            return false;
        }
        foreach (var argument in call.Arguments.Where(a => !a.IsImplicit && !a.Value.ConstantValue.HasValue))
        {
            var value = argument.Value;
            while (value is IConversionOperation conversion)
            {
                value = conversion.Operand;
            }
            if (argument.Parameter?.Ordinal == 0 && value is IParameterReferenceOperation)
            {
                continue;
            }
            if (value.DescendantsAndSelf().OfType<IParameterReferenceOperation>()
                .Any(reference => SymbolEqualityComparer.Default.Equals(reference.Parameter, arg)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsNullGuard(InvocationExpressionSyntax invocation, SemanticModel model) =>
        model.GetSymbolInfo(invocation).Symbol is IMethodSymbol { Name: "ThrowIfNull" } method
        && method.ContainingType.ToDisplayString() == "System.ArgumentNullException";

    private static bool GuardsParameter(InvocationExpressionSyntax invocation, IParameterSymbol arg,
        SemanticModel model) => model.GetOperation(invocation) is IInvocationOperation operation &&
        operation.Arguments.Any(argument => argument.Parameter?.Ordinal == 0 &&
            argument.Value is IConversionOperation { Operand: IParameterReferenceOperation reference } &&
            SymbolEqualityComparer.Default.Equals(reference.Parameter, arg));

    private const string DI_NAMESPACE = "Microsoft.Extensions.DependencyInjection";
    private const string DI_EXTENSIONS_NAMESPACE = DI_NAMESPACE + ".Extensions";
    private static readonly StringComparison _pathComparison = Path.DirectorySeparatorChar == '\\'
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
