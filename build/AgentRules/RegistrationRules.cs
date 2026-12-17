using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace SimpleAgent.Build;

/// <summary>Correlates registrations with service consumers and startup validation across source files.</summary>
internal static class RegistrationRules
{
    internal static void Register(CompilationStartAnalysisContext start, bool tests)
    {
        var validators = new ConcurrentDictionary<ITypeSymbol, bool>(SymbolEqualityComparer.Default);
        var pending = new ConcurrentBag<(ITypeSymbol Options, Location Location)>();
        var mappings = new ConcurrentDictionary<ITypeSymbol, INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var consumers = new ConcurrentBag<(IParameterSymbol Parameter, ParameterSyntax Node, SemanticModel Model)>();
        start.RegisterOperationAction(ctx =>
        {
            var call = (IInvocationOperation)ctx.Operation;
            var method = call.TargetMethod;
            if (!tests && method.Name == "AddOptions" && method.Arity == 1
                && method.ContainingNamespace.ToDisplayString() == DI_NAMESPACE)
            {
                CheckOptions(ctx, call, pending);
            }
            if (!DependencyRules.IsServiceOperation(method)
                || !method.Name.StartsWith("Add", StringComparison.Ordinal)
                    && !method.Name.StartsWith("TryAdd", StringComparison.Ordinal)
                || method.TypeArguments.FirstOrDefault() is not INamedTypeSymbol { TypeKind: TypeKind.Interface } api)
            {
                return;
            }
            if (api is { Name: "IValidateOptions", Arity: 1 }
                && api.ContainingNamespace.ToDisplayString() == "Microsoft.Extensions.Options")
            {
                validators.TryAdd(api.TypeArguments[0], true);
            }
            if (method.TypeArguments.Length == SERVICE_PAIR
                && method.TypeArguments[1] is INamedTypeSymbol implementation
                && implementation.AllInterfaces.Contains(api, SymbolEqualityComparer.Default))
            {
                mappings.TryAdd(implementation, api);
            }
            foreach (var argument in call.Arguments)
            {
                if (argument.Value is not IDelegateCreationOperation { Target: IAnonymousFunctionOperation factory })
                {
                    continue;
                }
                foreach (var result in factory.Body.Descendants().OfType<IReturnOperation>())
                {
                    var value = result.ReturnedValue;
                    while (value is IConversionOperation conversion)
                    {
                        value = conversion.Operand;
                    }
                    if (value is IObjectCreationOperation { Type: INamedTypeSymbol concrete }
                        && concrete.AllInterfaces.Contains(api, SymbolEqualityComparer.Default))
                    {
                        mappings.TryAdd(concrete, api);
                    }
                }
            }
        }, OperationKind.Invocation);

        start.RegisterSyntaxNodeAction(ctx =>
        {
            var parameter = (ParameterSyntax)ctx.Node;
            if (parameter.Parent?.Parent is ConstructorDeclarationSyntax or ClassDeclarationSyntax
                or StructDeclarationSyntax
                && ctx.SemanticModel.GetDeclaredSymbol(parameter, ctx.CancellationToken) is IParameterSymbol arg
                && arg.Type is INamedTypeSymbol { TypeKind: TypeKind.Class, IsRecord: false } type
                && !type.AllInterfaces.IsEmpty && !type.AllInterfaces.Any(i => i.Name == "I" + type.Name))
            {
                consumers.Add((arg, parameter, ctx.SemanticModel));
            }
        }, SyntaxKind.Parameter);
        start.RegisterCompilationEndAction(ctx =>
        {
            foreach (var check in pending)
            {
                if (!validators.ContainsKey(check.Options))
                {
                    ctx.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Configuration, check.Location));
                }
            }
            foreach (var (arg, node, model) in consumers)
            {
                if (!mappings.TryGetValue(arg.Type, out var service)
                    && !SymbolEqualityComparer.Default.Equals(arg.Type.ContainingAssembly, ctx.Compilation.Assembly))
                {
                    service = arg.Type.AllInterfaces.FirstOrDefault(IsProjectContract);
                }
                if (service is not null && !ContractRules.Forwarded(node.Parent!.Parent!, arg, service, model))
                {
                    ctx.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.ConcreteService,
                        node.GetLocation(), service.Name));
                }
            }
        });
    }

    private static bool IsProjectContract(INamedTypeSymbol type)
    {
        string assembly = type.ContainingAssembly.Name;
        string ns = type.ContainingNamespace.ToDisplayString();
        return type.DeclaredAccessibility == Accessibility.Public && assembly != "System"
            && ns != "System" && !ns.StartsWith("System.", StringComparison.Ordinal)
            && !assembly.StartsWith("System.", StringComparison.Ordinal)
            && !assembly.StartsWith("Microsoft.", StringComparison.Ordinal)
            && type.GetMembers().OfType<IMethodSymbol>().Any(member => !member.IsStatic);
    }

    private static void CheckOptions(OperationAnalysisContext context, IInvocationOperation call,
        ConcurrentBag<(ITypeSymbol Options, Location Location)> pending)
    {
        bool startup = false;
        bool validated = false;
        for (var node = call.Parent; node is IArgumentOperation or IInvocationOperation; node = node.Parent)
        {
            if (node is IInvocationOperation next
                && next.TargetMethod.ContainingNamespace.ToDisplayString()
                    is DI_NAMESPACE or "Microsoft.Extensions.Options")
            {
                startup |= next.TargetMethod.Name == "ValidateOnStart";
                validated |= next.TargetMethod.Name is "Validate" or "ValidateDataAnnotations";
            }
        }
        if (!startup)
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Configuration, call.Syntax.GetLocation()));
        }
        else if (!validated)
        {
            pending.Add((call.TargetMethod.TypeArguments[0], call.Syntax.GetLocation()));
        }
    }

    private const int SERVICE_PAIR = 2;
    private const string DI_NAMESPACE = "Microsoft.Extensions.DependencyInjection";
}
