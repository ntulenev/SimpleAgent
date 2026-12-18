using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace SimpleAgent.Build;

/// <summary>Checks method names, injected services, collection contracts and JSON field names.</summary>
internal static class ContractRules
{
    internal static void Register(CompilationStartAnalysisContext start, bool tests)
    {
        start.RegisterSyntaxNodeAction(CheckName, SyntaxKind.MethodDeclaration, SyntaxKind.LocalFunctionStatement);
        RegistrationRules.Register(start, tests);
        start.RegisterSyntaxNodeAction(ctx => CheckParameter(ctx, tests), SyntaxKind.Parameter);
        if (!tests)
        {
            start.RegisterOperationAction(CheckRpc, OperationKind.Argument);
            start.RegisterOperationAction(CheckSnapshotAssignment, OperationKind.SimpleAssignment,
                OperationKind.PropertyInitializer);
            start.RegisterSyntaxNodeAction(CheckKeys, SyntaxKind.CompilationUnit);
            start.RegisterSyntaxNodeAction(PayloadRules.Check, SyntaxKind.CompilationUnit);
            start.RegisterSyntaxNodeAction(CheckMethod, SyntaxKind.MethodDeclaration);
            start.RegisterSyntaxNodeAction(CheckProperty, SyntaxKind.PropertyDeclaration);
        }
    }

    private static void CheckName(SyntaxNodeAnalysisContext context)
    {
        var node = context.Node;
        var name = node is MethodDeclarationSyntax declaration
            ? declaration.Identifier : ((LocalFunctionStatementSyntax)node).Identifier;
        if (name.ValueText.EndsWith("Async", StringComparison.Ordinal)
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
        context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.AsyncName, name.GetLocation(),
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
        if (owner is not (ConstructorDeclarationSyntax or MethodDeclarationSyntax or RecordDeclarationSyntax
                or ClassDeclarationSyntax or StructDeclarationSyntax)
            || context.SemanticModel.GetDeclaredSymbol(node, context.CancellationToken) is not IParameterSymbol arg)
        {
            return;
        }
        if (!tests && (owner is MethodDeclarationSyntax { Parent: InterfaceDeclarationSyntax }
            || owner is RecordDeclarationSyntax && arg.ContainingType.DeclaredAccessibility == Accessibility.Public
                && !arg.ContainingType.Name.EndsWith("Options", StringComparison.Ordinal)))
        {
            if (arg.Type is not IArrayTypeSymbol || !CompatibleArray(arg))
            {
                CheckCollection(context, arg.Type, node.Identifier);
            }
        }
        if (owner is MethodDeclarationSyntax method)
        {
            if (!tests && arg.ContainingSymbol.DeclaredAccessibility == Accessibility.Public && arg.Type.IsReferenceType
                && arg.RefKind == RefKind.None && !arg.IsOptional
                && arg.NullableAnnotation == NullableAnnotation.NotAnnotated
                && !DependencyRules.IsLogger(arg.Type) && ParameterFlow.UnsafeAccess(context, method, arg))
            {
                context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.RequiredService, node.GetLocation(),
                    arg.Name));
            }
            return;
        }
        if (owner is not (ConstructorDeclarationSyntax or ClassDeclarationSyntax or StructDeclarationSyntax))
        {
            return;
        }

        if (!tests && arg.Type.TypeKind == TypeKind.Class && !arg.IsOptional && arg.RefKind == RefKind.None
            && arg.NullableAnnotation == NullableAnnotation.NotAnnotated
            && (owner is ConstructorDeclarationSyntax constructor
                ? ParameterFlow.UnsafeAccess(context, constructor, arg)
                : owner is TypeDeclarationSyntax declaration
                    && !GuardedInitializer(declaration, arg, context.SemanticModel, allowForwarding: true)))
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.RequiredService, node.GetLocation(),
                arg.Name));
        }
        if (arg.Type.ContainingNamespace?.ToDisplayString() is COLLECTIONS or "System.Collections")
        {
            return;
        }
        if (arg.Type is INamedTypeSymbol { TypeKind: TypeKind.Class, IsRecord: false } implementation
            && implementation.AllInterfaces.FirstOrDefault(contract => contract.Name == "I" + implementation.Name)
                is { } service)
        {
            if (!Forwarded(owner, arg, service, context.SemanticModel))
            {
                context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.ConcreteService,
                    node.GetLocation(), service.Name));
            }
        }
        if (!tests && arg.Type.TypeKind is TypeKind.Interface or TypeKind.Delegate && !arg.IsOptional
            && arg.NullableAnnotation != NullableAnnotation.Annotated && !DependencyRules.IsLogger(arg.Type)
            && (arg.Type.TypeKind == TypeKind.Delegate || !Forwarded(owner, arg, arg.Type, context.SemanticModel))
            && !(owner is TypeDeclarationSyntax primary
                ? GuardedInitializer(primary, arg, context.SemanticModel)
                : DependencyRules.Guarded(node, arg, context.SemanticModel)))
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.RequiredService, node.GetLocation(),
                arg.Name));
        }
    }

    private static bool GuardedInitializer(TypeDeclarationSyntax owner, IParameterSymbol arg, SemanticModel model,
        bool allowForwarding = false)
    {
        foreach (var use in owner.DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            if (use.Identifier.ValueText != arg.Name
                || !SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(use).Symbol, arg))
            {
                continue;
            }
            if (use.Ancestors().Any(n => n is InvocationExpressionSyntax
                { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } }))
            {
                continue;
            }
            if (allowForwarding && use.Parent is ArgumentSyntax { Parent.Parent: PrimaryConstructorBaseTypeSyntax })
            {
                continue;
            }
            return use.Parent is BinaryExpressionSyntax { Right: ThrowExpressionSyntax } guard
                && guard.IsKind(SyntaxKind.CoalesceExpression) && guard.Left == use
                && guard.FirstAncestorOrSelf<EqualsValueClauseSyntax>()?.Parent
                    is PropertyDeclarationSyntax or VariableDeclaratorSyntax { Parent.Parent: FieldDeclarationSyntax };
        }
        return allowForwarding;
    }

    internal static bool Forwarded(SyntaxNode owner, IParameterSymbol arg, ITypeSymbol contract,
        SemanticModel model) => owner is ConstructorDeclarationSyntax { Initializer: { } initializer }
        && initializer.ArgumentList.Arguments.Any(a =>
            model.GetOperation(a) is Microsoft.CodeAnalysis.Operations.IArgumentOperation { Parameter: { } target }
            && (SymbolEqualityComparer.Default.Equals(target.Type, contract)
                || SymbolEqualityComparer.Default.Equals(target.Type, arg.Type))
            && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(
                a.Expression is CastExpressionSyntax cast ? cast.Expression : a.Expression).Symbol, arg));

    private static void CheckMethod(SyntaxNodeAnalysisContext context)
    {
        var node = (MethodDeclarationSyntax)context.Node;
        if (context.SemanticModel.GetDeclaredSymbol(node, context.CancellationToken) is not
            { DeclaredAccessibility: Accessibility.Public or Accessibility.Internal, ReturnsVoid: false } method
            || method.ContainingType.Name.EndsWith("Options", StringComparison.Ordinal))
        {
            return;
        }
        if (method.ContainingType.TypeKind == TypeKind.Interface)
        {
            CheckCollection(context, method.ReturnType, node.Identifier);
        }
        else if (method.ReturnType.SpecialType != SpecialType.System_String
            && (method.ReturnType is IArrayTypeSymbol or INamedTypeSymbol { IsGenericType: true }
                || method.ReturnType.SpecialType == SpecialType.System_Collections_IEnumerable)
            && SnapshotRules.ExposesStorage(context, node.ExpressionBody, node.Body))
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Collection, node.Identifier.GetLocation()));
        }
    }

    private static void CheckSnapshotAssignment(OperationAnalysisContext context)
    {
        var (property, value) = context.Operation switch
        {
            ISimpleAssignmentOperation { Target: IPropertyReferenceOperation target } assignment =>
                (target.Property, assignment.Value),
            IPropertyInitializerOperation initializer =>
                (initializer.InitializedProperties.FirstOrDefault(), initializer.Value),
            _ => (null, null)
        };
        if (property?.GetMethod?.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal)
            || !property.Locations.Any(site => site.IsInSource)
            || property.ContainingType.Name.EndsWith("Options", StringComparison.Ordinal)
            || property.Type is not INamedTypeSymbol
            {
                Name: "IReadOnlyList" or "IReadOnlyCollection"
                or "IReadOnlyDictionary" or "IReadOnlySet" or "IEnumerable"
            } type
            || type.ContainingNamespace.ToDisplayString() != COLLECTIONS || value is null)
        {
            return;
        }

        if (ReachingValues.Alternatives(context, value).Any(source => SharesMutableStorage(context, source)))
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Collection, value.Syntax.GetLocation()));
        }
    }

    private static bool SharesMutableStorage(OperationAnalysisContext context, IOperation source)
    {
        if (source is IParameterReferenceOperation input)
        {
            return Mutable(input.Parameter.Type);
        }
        // An application helper that returns a mutable index also exposes that index to the getter.
        if (source is IInvocationOperation helper && helper.TargetMethod.Locations.Any(site => site.IsInSource)
            && Mutable(helper.TargetMethod.ReturnType))
        {
            return true;
        }

        var wrapped = source switch
        {
            IInvocationOperation { TargetMethod.Name: "AsReadOnly" } call
                when call.TargetMethod.ContainingType.ToDisplayString() == "System.Array"
                    || call.TargetMethod.ContainingType.ContainingNamespace.ToDisplayString() == COLLECTIONS =>
                call.Instance ?? call.Arguments.FirstOrDefault()?.Value,
            IObjectCreationOperation { Type.Name: "ReadOnlyCollection" or "ReadOnlyDictionary" } creation
                when creation.Type?.ContainingNamespace.ToDisplayString() == "System.Collections.ObjectModel" =>
                creation.Arguments.FirstOrDefault()?.Value,
            _ => null
        };
        return wrapped is not null && ReachingValues.Alternatives(context, wrapped)
            .OfType<IParameterReferenceOperation>().Any(parameter => Mutable(parameter.Parameter.Type));
    }

    private static void CheckProperty(SyntaxNodeAnalysisContext context)
    {
        var node = (PropertyDeclarationSyntax)context.Node;
        if (context.SemanticModel.GetDeclaredSymbol(node, context.CancellationToken) is not IPropertySymbol property)
        {
            return;
        }
        var getter = node.AccessorList?.Accessors.FirstOrDefault(a => a.IsKind(SyntaxKind.GetAccessorDeclaration));
        if (getter is { Body: null, ExpressionBody: null }
            && (property.ContainingType.TypeKind == TypeKind.Interface
                || property.DeclaredAccessibility == Accessibility.Internal
                    && !property.ContainingType.Name.EndsWith("Options", StringComparison.Ordinal)
                || property.ContainingType is { IsRecord: true, DeclaredAccessibility: Accessibility.Public }
                    && !property.ContainingType.Name.EndsWith("Options", StringComparison.Ordinal)
                    && property.DeclaredAccessibility == Accessibility.Public))
        {
            // Existing MCP implementations supply arrays. New consumers use ServerTools.
            if (property.Name != "ConnectedServers"
                || property.ContainingType.ToDisplayString() != "SimpleAgent.Mcp.IMcpSession")
            {
                CheckCollection(context, property.Type, node.Identifier);
            }
        }
        if (property.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal)
            || property.ContainingType.Name.EndsWith("Options", StringComparison.Ordinal))
        {
            return;
        }
        if (SnapshotRules.ExposesStorage(context, node, getter))
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Collection, node.Identifier.GetLocation()));
        }
    }

    private static bool CompatibleArray(IParameterSymbol parameter) => parameter.IsParams
        || parameter is
        {
            Ordinal: FILE_PARAMETER_INDEX, Name: "files", Type: IArrayTypeSymbol
            { Rank: 1, ElementType.SpecialType: SpecialType.System_String }
        }
            && parameter.ContainingType.ToDisplayString() == "SimpleAgent.Hosting.IWorkEngine"
            && parameter.ContainingSymbol.Name is "StartAsync" or "StartValidatedAsync";

    private static void CheckCollection(SyntaxNodeAnalysisContext context, ITypeSymbol type, SyntaxToken token)
    {
        if (Mutable(type))
        {
            context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.Collection, token.GetLocation()));
        }
    }

    internal static bool Mutable(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol)
        {
            return true;
        }
        if (type is not INamedTypeSymbol collection || !collection.IsGenericType
            || collection.ContainingNamespace.ToDisplayString() is not (COLLECTIONS or "System.Collections.Immutable"))
        {
            return false;
        }
        return collection.Name is "List" or "Dictionary" or "HashSet" or "IList" or "IDictionary" or "ICollection"
            or "Queue" or "Stack" or "ISet" or "SortedSet" or "SortedDictionary" or "LinkedList" or "SortedList"
            || collection.TypeArguments.Any(Mutable);
    }

    private static void CheckProtocolValues(SyntaxNodeAnalysisContext context)
    {
        foreach (var schema in context.Node.DescendantNodes().OfType<AnonymousObjectMemberDeclaratorSyntax>())
        {
            if (schema.NameEquals?.Name.Identifier.ValueText != "enum"
                || schema.FirstAncestorOrSelf<TypeDeclarationSyntax>() is not { } owner)
            {
                continue;
            }
            var options = schema.Expression.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(value => value.IsKind(SyntaxKind.StringLiteralExpression)).ToArray();
            if (options.Length == 0)
            {
                continue;
            }
            var literals = owner.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(value => value.IsKind(SyntaxKind.StringLiteralExpression))
                .ToLookup(value => value.Token.ValueText, StringComparer.Ordinal);
            foreach (var option in options)
            {
                string key = option.Token.ValueText;
                if (literals[key].Any(value => value.SpanStart != option.SpanStart))
                {
                    context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.JsonKey, option.GetLocation(), key));
                }
            }
        }
    }

    private static void CheckRpc(OperationAnalysisContext context)
    {
        if (context.Operation is not IArgumentOperation { Parameter.Name: "method", Parent: IInvocationOperation call }
            argument || call.TargetMethod.Name != "CallAsync" || call.TargetMethod.ContainingType.ToDisplayString()
                != "SimpleAgent.Hosting.CodexProtocol")
        {
            return;
        }
        foreach (var source in ReachingValues.Alternatives(context, argument.Value))
        {
            if (source is ILiteralOperation { IsImplicit: false, ConstantValue.Value: string method })
            {
                context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.JsonKey,
                    source.Syntax.GetLocation(), method));
            }
        }
    }

    private static void CheckKeys(SyntaxNodeAnalysisContext context)
    {
        CheckProtocolValues(context);
        var seen = new HashSet<(int Type, string Protocol, string Key)>();
        foreach (var call in context.Node.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is not MemberAccessExpressionSyntax access
                || access.Name.Identifier.ValueText is not ("GetProperty" or "TryGetProperty"
                    or "WriteString" or "WritePropertyName" or "Required")
                || call.ArgumentList.Arguments.FirstOrDefault()?.Expression is not LiteralExpressionSyntax literal
                || !literal.IsKind(SyntaxKind.StringLiteralExpression)
                || context.SemanticModel.GetSymbolInfo(call, context.CancellationToken).Symbol
                    is not IMethodSymbol method
                || method.ContainingType.ToDisplayString() is not ("System.Text.Json.JsonElement"
                    or "System.Text.Json.Utf8JsonWriter" or "SimpleAgent.Tools.JsonFields"
                    or "SimpleAgent.OpenAI.JsonFields"))
            {
                continue;
            }

            var owner = call.FirstAncestorOrSelf<TypeDeclarationSyntax>();
            string key = literal.Token.ValueText;
            if (method.Name == "Required" || !seen.Add((owner?.SpanStart ?? 0, method.ContainingType.Name, key)))
            {
                context.ReportDiagnostic(Diagnostic.Create(AgentRulesAnalyzer.JsonKey, literal.GetLocation(), key));
            }
        }
    }

    private const int FILE_PARAMETER_INDEX = 2;
    private const string COLLECTIONS = "System.Collections.Generic";
}
