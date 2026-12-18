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
        var factoryReturns = new ConcurrentDictionary<Location, bool>();
        var creations = new ConcurrentBag<(ITypeSymbol Type, Location Location, INamedTypeSymbol? Desktop)>();
        start.RegisterOperationAction(ctx =>
        {
            var creation = (IObjectCreationOperation)ctx.Operation;
            if (creation.Type is not INamedTypeSymbol { IsRecord: false } type || type.AllInterfaces.IsEmpty
                || DependencyRules.IsComposition(ctx.Options, ctx.ContainingSymbol, creation.Syntax.SyntaxTree)
                || IsServiceFactory(ctx, creation, type))
            {
                return;
            }
            var desktop = !tests && InfrastructureRules.DesktopView(ctx.ContainingSymbol.ContainingType)
                ? DesktopContract(type) : null;
            creations.Add((type, creation.Syntax.GetLocation(), desktop));
        }, OperationKind.ObjectCreation);
        var validators = new ConcurrentDictionary<ITypeSymbol, bool>(SymbolEqualityComparer.Default);
        var pending = new ConcurrentBag<(ITypeSymbol Options, Location Location)>();
        var mappings = new ConcurrentDictionary<ITypeSymbol, INamedTypeSymbol>(SymbolEqualityComparer.Default);
        if (!tests)
        {
            IncludeHostAdapters(start.Compilation, mappings);
        }
        start.RegisterOperationAction(ctx =>
        {
            var descriptor = (IObjectCreationOperation)ctx.Operation;
            if (IsDescriptor(descriptor.Type))
            {
                RegisterTypes(ctx, descriptor.Arguments, mappings, factoryReturns);
            }
        }, OperationKind.ObjectCreation);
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
            if (!IsDescriptor(method.ContainingType) && (!DependencyRules.IsServiceOperation(method)
                || !method.Name.StartsWith("Add", StringComparison.Ordinal)
                    && !method.Name.StartsWith("TryAdd", StringComparison.Ordinal)))
            {
                return;
            }
            if (method.TypeArguments.FirstOrDefault() is not INamedTypeSymbol { TypeKind: TypeKind.Interface } api)
            {
                RegisterTypes(ctx, call.Arguments, mappings, factoryReturns);
                return;
            }
            if (api is { Name: "IValidateOptions", Arity: 1 }
                && api.ContainingNamespace.ToDisplayString() == "Microsoft.Extensions.Options"
                && !method.Name.StartsWith("AddKeyed", StringComparison.Ordinal)
                && !method.Name.StartsWith("TryAddKeyed", StringComparison.Ordinal))
            {
                validators.TryAdd(api.TypeArguments[0], true);
            }
            if (method.TypeArguments.Length == SERVICE_PAIR
                && method.TypeArguments[1] is INamedTypeSymbol implementation
                && implementation.AllInterfaces.Contains(api, SymbolEqualityComparer.Default))
            {
                mappings.TryAdd(implementation, api);
            }
            RegisterFactories(ctx, call.Arguments, api, mappings, factoryReturns);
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
            foreach (var (type, location, desktop) in creations)
            {
                var contract = mappings.TryGetValue(type, out var registered) ? registered : desktop;
                if (contract is not null && !factoryReturns.ContainsKey(location))
                {
                    ctx.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.ManualService, location, contract.Name));
                }
            }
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

    private static INamedTypeSymbol? DesktopContract(INamedTypeSymbol implementation)
    {
        if (implementation.TypeKind != TypeKind.Class)
        {
            return null;
        }
        foreach (var api in implementation.AllInterfaces)
        {
            if (api.Name != "I" + implementation.Name && !api.GetMembers().OfType<IMethodSymbol>()
                .Any(method => method is { IsStatic: false, MethodKind: MethodKind.Ordinary }))
            {
                continue;
            }
            string scope = api.ContainingNamespace.ToDisplayString();
            if (scope is "SealBot" or "SimpleAgent" || scope.StartsWith("SealBot.", StringComparison.Ordinal)
                || scope.StartsWith("SimpleAgent.", StringComparison.Ordinal) && scope != "SimpleAgent.Models"
                    && !scope.StartsWith("SimpleAgent.Models.", StringComparison.Ordinal))
            {
                return api;
            }
        }
        return null;
    }

    private static void IncludeHostAdapters(Compilation compilation,
        ConcurrentDictionary<ITypeSymbol, INamedTypeSymbol> mappings)
    {
        // AgentHost registers these implementations in a separate compilation.
        Include("SimpleAgent.Tools.ArchiveReader", "SimpleAgent.Abstractions.IArchiveMemberReader");
        Include("SimpleAgent.Tools.DownloadDecoder", "SimpleAgent.Abstractions.IDownloadDecoder");
        Include("SimpleAgent.Tools.LocalFunctionDispatcher", "SimpleAgent.Tools.ILocalFunctionDispatcher");

        void Include(string implementation, string contract)
        {
            if (compilation.GetTypeByMetadataName(implementation) is { } type
                && compilation.GetTypeByMetadataName(contract) is { } api
                && type.AllInterfaces.Contains(api, SymbolEqualityComparer.Default))
            {
                mappings.TryAdd(type, api);
            }
        }
    }

    private static bool IsDescriptor(ITypeSymbol? type) => type?.Name == "ServiceDescriptor"
        && type.ContainingNamespace.ToDisplayString() == DI_NAMESPACE;

    private static void RegisterTypes(OperationAnalysisContext context, IEnumerable<IArgumentOperation> arguments,
        ConcurrentDictionary<ITypeSymbol, INamedTypeSymbol> mappings,
        ConcurrentDictionary<Location, bool> factoryReturns)
    {
        INamedTypeSymbol? Argument(string name) =>
            arguments.FirstOrDefault(argument => argument.Parameter?.Name == name) is { } argument
                ? ReachingValues.Of(context, argument.Value).OfType<ITypeOfOperation>()
                    .Select(value => value.TypeOperand).OfType<INamedTypeSymbol>().FirstOrDefault()
                : null;
        if (Argument("serviceType") is not { TypeKind: TypeKind.Interface } service)
        {
            return;
        }
        if (Argument("implementationType") is { } implementation
            && implementation.AllInterfaces.Contains(service, SymbolEqualityComparer.Default))
        {
            mappings.TryAdd(implementation, service);
        }
        RegisterFactories(context, arguments, service, mappings, factoryReturns);
    }

    private static void RegisterFactories(OperationAnalysisContext context, IEnumerable<IArgumentOperation> arguments,
        INamedTypeSymbol api, ConcurrentDictionary<ITypeSymbol, INamedTypeSymbol> mappings,
        ConcurrentDictionary<Location, bool> factoryReturns)
    {
        foreach (var argument in arguments)
        {
            if (argument.Parameter?.Name is "implementationInstance" or "instance")
            {
                foreach (var source in ReachingValues.Alternatives(context, argument.Value)
                    .OfType<IObjectCreationOperation>())
                {
                    if (source.Type is INamedTypeSymbol concrete
                        && concrete.AllInterfaces.Contains(api, SymbolEqualityComparer.Default))
                    {
                        mappings.TryAdd(concrete, api);
                        factoryReturns.TryAdd(source.Syntax.GetLocation(), true);
                    }
                }
            }
            if (argument.Value is not IDelegateCreationOperation factory)
            {
                continue;
            }
            IOperation? body = factory.Target switch
            {
                IAnonymousFunctionOperation lambda => lambda.Body,
                IMethodReferenceOperation method when method.Method.DeclaringSyntaxReferences
                    .FirstOrDefault()?.GetSyntax(context.CancellationToken) is { } declaration =>
                    context.Compilation.GetSemanticModel(declaration.SyntaxTree)
                        .GetOperation(declaration, context.CancellationToken),
                _ => null
            };
            if (body is null)
            {
                continue;
            }
            foreach (var result in body.Descendants().OfType<IReturnOperation>())
            {
                if (result.ReturnedValue is not { } value)
                {
                    continue;
                }
                var sources = ReachingValues.Alternatives(context, value);
                foreach (var source in sources.OfType<IObjectCreationOperation>())
                {
                    if (source.Type is INamedTypeSymbol concrete
                        && concrete.AllInterfaces.Contains(api, SymbolEqualityComparer.Default))
                    {
                        mappings.TryAdd(concrete, api);
                        factoryReturns.TryAdd(source.Syntax.GetLocation(), true);
                    }
                }
            }
        }
    }

    private static bool IsServiceFactory(OperationAnalysisContext context, IObjectCreationOperation creation,
        INamedTypeSymbol implementation)
    {
        if (context.ContainingSymbol is IMethodSymbol method
            && method.ContainingType?.Name.EndsWith("Factory", StringComparison.Ordinal) == true
            && implementation.AllInterfaces.Contains(method.ReturnType, SymbolEqualityComparer.Default))
        {
            return true;
        }
        for (var parent = creation.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is IObjectCreationOperation descriptor && IsDescriptor(descriptor.Type)
                || parent is IInvocationOperation call && (IsDescriptor(call.TargetMethod.ContainingType)
                    || DependencyRules.IsServiceOperation(call.TargetMethod) && call.TargetMethod.Name.Contains("Add")))
            {
                return true;
            }
        }
        return false;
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
