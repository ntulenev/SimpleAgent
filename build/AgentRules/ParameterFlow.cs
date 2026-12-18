using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace SimpleAgent.Build;

/// <summary>Follows paths on which a required argument can still reach a member access without a guard.</summary>
internal static class ParameterFlow
{
    internal static bool UnsafeAccess(SyntaxNodeAnalysisContext context, BaseMethodDeclarationSyntax method,
        IParameterSymbol parameter)
    {
        if (method.Body is null && method.ExpressionBody is null)
        {
            return false;
        }
        var graph = context.SemanticModel.GetOperation(method, context.CancellationToken) switch
        {
            IMethodBodyOperation { Parent: null } body => ControlFlowGraph.Create(body, context.CancellationToken),
            IConstructorBodyOperation { Parent: null } ctor =>
                ControlFlowGraph.Create(ctor, context.CancellationToken),
            _ => null
        };
        if (graph is null)
        {
            return false;
        }
        var pending = new Stack<(BasicBlock Block, HashSet<ISymbol> Aliases, HashSet<ISymbol> Wrapped)>();
        var seen = new Dictionary<int, List<(HashSet<ISymbol> Aliases, HashSet<ISymbol> Wrapped)>>();
        pending.Push((graph.Blocks[0], new HashSet<ISymbol>(SymbolEqualityComparer.Default) { parameter },
            new HashSet<ISymbol>(SymbolEqualityComparer.Default)));
        while (pending.Count != 0)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var (block, aliases, wrapped) = pending.Pop();
            if (!block.IsReachable)
            {
                continue;
            }
            if (!seen.TryGetValue(block.Ordinal, out var inputs))
            {
                inputs = [];
                seen.Add(block.Ordinal, inputs);
            }
            // A guard on a conditional alias only protects the paths where it still holds the input.
            if (inputs.Any(path => path.Aliases.SetEquals(aliases) && path.Wrapped.SetEquals(wrapped)))
            {
                continue;
            }
            inputs.Add((aliases, wrapped));
            wrapped = Copy(wrapped);
            aliases = Copy(aliases);
            // Roslyn omits exceptional edges from ordinary successors. A guard inside a try can itself throw.
            for (var region = block.EnclosingRegion; region is not null; region = region.EnclosingRegion)
            {
                if (region.Kind == ControlFlowRegionKind.Try && region.EnclosingRegion is { } outer)
                {
                    foreach (var handler in outer.NestedRegions.Skip(1))
                    {
                        pending.Push((graph.Blocks[handler.FirstBlockOrdinal], Copy(aliases), Copy(wrapped)));
                    }
                }
            }

            bool guarded = false;
            foreach (var operation in block.Operations)
            {
                if (UnsafeUse(operation, parameter, aliases))
                {
                    return true;
                }
                foreach (var assignment in operation.DescendantsAndSelf().OfType<ISimpleAssignmentOperation>())
                {
                    ISymbol? target = assignment.Target switch
                    {
                        ILocalReferenceOperation local => local.Local,
                        IParameterReferenceOperation argument => argument.Parameter,
                        _ => null
                    };
                    if (target is not null)
                    {
                        // A wrapper can return the input, but testing the wrapper never guards its contents.
                        bool direct = RefersTo(assignment.Value, parameter, aliases);
                        if (!direct && ReturnsParameter(assignment.Value, parameter, aliases, wrapped))
                        {
                            wrapped.Add(target);
                        }
                        else
                        {
                            wrapped.Remove(target);
                        }
                        if (direct)
                        {
                            aliases.Add(target);
                        }
                        else
                        {
                            aliases.Remove(target);
                        }
                    }
                }
                if (operation is IExpressionStatementOperation { Operation: IInvocationOperation invocation }
                    && (Guards(invocation, parameter, aliases)
                        || ChecksInInitializer(context, invocation, parameter, aliases)))
                {
                    guarded = true;
                    break;
                }
            }
            if (guarded)
            {
                continue;
            }
            if (block.BranchValue is { } test && (UnsafeUse(test, parameter, aliases)
                || block.FallThroughSuccessor?.Semantics == ControlFlowBranchSemantics.Return
                    && ReturnsParameter(test, parameter, aliases, wrapped)))
            {
                return true;
            }

            bool? nullPath = aliases.Contains(parameter) ? NullBranch(block.BranchValue, parameter) : null;
            // A coalescing throw tests the captured argument before entering the filesystem call.
            if (block.BranchValue is IIsNullOperation { Operand: IFlowCaptureReferenceOperation reference }
                && block.Operations.OfType<IFlowCaptureOperation>().Any(capture =>
                    capture.Id.Equals(reference.Id) && RefersTo(capture.Value, parameter, aliases)))
            {
                nullPath = true;
            }
            bool onTrue = block.ConditionKind == ControlFlowConditionKind.WhenTrue;
            if (block.ConditionalSuccessor?.Destination is { } branch && (nullPath is null || nullPath == onTrue))
            {
                pending.Push((branch, aliases, wrapped));
            }
            if (block.FallThroughSuccessor?.Destination is { } next && (nullPath is null || nullPath != onTrue))
            {
                pending.Push((next, aliases, wrapped));
            }
        }
        return false;
    }

    private static bool ChecksInInitializer(SyntaxNodeAnalysisContext context, IInvocationOperation call,
        IParameterSymbol parameter, HashSet<ISymbol> aliases)
    {
        if (call.TargetMethod.MethodKind != MethodKind.Constructor)
        {
            return false;
        }
        foreach (var argument in call.Arguments)
        {
            if (argument.Value is not IInvocationOperation { TargetMethod.IsStatic: true } helper)
            {
                continue;
            }
            foreach (var input in helper.Arguments)
            {
                if (RefersTo(input.Value, parameter, aliases)
                    && input.Parameter?.DeclaringSyntaxReferences.FirstOrDefault()
                        ?.GetSyntax(context.CancellationToken) is ParameterSyntax node
                    && node.Parent?.Parent is MethodDeclarationSyntax
                    && context.Compilation.ContainsSyntaxTree(node.SyntaxTree))
                {
                    var model = context.Compilation.GetSemanticModel(node.SyntaxTree);
                    if (model.GetDeclaredSymbol(node) is IParameterSymbol target
                        && DependencyRules.Guarded(node, target, model))
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    private static HashSet<ISymbol> Copy(HashSet<ISymbol> symbols) =>
        new(symbols, SymbolEqualityComparer.Default);

    private static bool UnsafeUse(IOperation root, IParameterSymbol parameter, HashSet<ISymbol> aliases)
    {
        foreach (var operation in root.DescendantsAndSelf())
        {
            if (parameter.ContainingSymbol is IMethodSymbol
                { MethodKind: MethodKind.Constructor, DeclaredAccessibility: not Accessibility.Private }
                && operation is ISimpleAssignmentOperation
                {
                    Target: IFieldReferenceOperation or IPropertyReferenceOperation
                } assignment && RefersTo(assignment.Value, parameter, aliases))
            {
                return true;
            }
            if (aliases.Count != 0 && StartsFileWork(operation))
            {
                return true;
            }
            var receiver = operation switch
            {
                IIsPatternOperation { Pattern: IListPatternOperation } list => list.Value,
                IIsPatternOperation { Pattern: INegatedPatternOperation { Pattern: IListPatternOperation } } notList
                    => notList.Value,
                IMemberReferenceOperation member => member.Instance,
                IArrayElementReferenceOperation element => element.ArrayReference,
                IInvocationOperation call when call.TargetMethod.IsExtensionMethod =>
                    call.Instance ?? call.Arguments.FirstOrDefault()?.Value,
                IInvocationOperation call => call.Instance,
                _ => null
            };
            if (RefersTo(receiver, parameter, aliases))
            {
                return true;
            }
        }
        return false;
    }

    private static bool ReturnsParameter(IOperation value, IParameterSymbol parameter, HashSet<ISymbol> aliases,
        HashSet<ISymbol> wrapped)
    {
        while (value is IConversionOperation conversion)
        {
            value = conversion.Operand;
        }
        return RefersTo(value, parameter, aliases) || RefersTo(value, parameter, wrapped)
            || value is IInvocationOperation { TargetMethod.Name: "FromResult" } call
            && call.TargetMethod.ContainingType.ToDisplayString() is "System.Threading.Tasks.Task"
                or "System.Threading.Tasks.ValueTask"
            && call.Arguments.Any(arg => RefersTo(arg.Value, parameter, aliases));
    }

    private static bool StartsFileWork(IOperation operation) => operation switch
    {
        IInvocationOperation directory when directory.TargetMethod.ContainingType?.ToDisplayString()
            == "System.IO.Directory" => directory.TargetMethod.Name is "CreateDirectory" or "CreateTempSubdirectory"
                or "Move" or "Delete",
        IInvocationOperation call when call.TargetMethod.ContainingType?.ToDisplayString() == "System.IO.File" =>
            call.TargetMethod.Name is "Move" or "Copy" or "Delete" or "Replace"
                || call.TargetMethod.Name.StartsWith("Open", StringComparison.Ordinal)
                || call.TargetMethod.Name.StartsWith("Read", StringComparison.Ordinal)
                || call.TargetMethod.Name.StartsWith("Create", StringComparison.Ordinal)
                || call.TargetMethod.Name.StartsWith("Write", StringComparison.Ordinal)
                || call.TargetMethod.Name.StartsWith("Append", StringComparison.Ordinal),
        IInvocationOperation mutation when mutation.TargetMethod.ContainingType?.ToDisplayString()
            is "System.IO.FileInfo" or "System.IO.DirectoryInfo" or "System.IO.FileSystemInfo" =>
            mutation.TargetMethod.Name is "MoveTo" or "CopyTo" or "Replace" or "Delete" or "Create"
                or "CreateSubdirectory" or "CreateText" or "AppendText" or "Open" or "OpenText" or "OpenRead"
                or "OpenWrite" or "CreateAsSymbolicLink",
        IObjectCreationOperation creation => InfrastructureRules.OpensPath(creation),
        _ => false
    };

    private static bool RefersTo(IOperation? value, IParameterSymbol parameter, HashSet<ISymbol> aliases)
    {
        while (value is IConversionOperation conversion)
        {
            value = conversion.Operand;
        }
        if (value is IInvocationOperation call)
        {
            foreach (var attribute in call.TargetMethod.GetReturnTypeAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString()
                        == "System.Diagnostics.CodeAnalysis.NotNullIfNotNullAttribute"
                    && attribute.ConstructorArguments.FirstOrDefault().Value is string name
                    && call.Arguments.Any(arg => arg.Parameter?.Name == name
                        && RefersTo(arg.Value, parameter, aliases)))
                {
                    return true;
                }
            }
        }
        return value is IParameterReferenceOperation argument && aliases.Contains(argument.Parameter)
            || value is ILocalReferenceOperation local && aliases.Contains(local.Local);
    }

    private static bool IsParameter(IOperation? value, IParameterSymbol parameter)
    {
        while (value is IConversionOperation { IsImplicit: true } conversion)
        {
            value = conversion.Operand;
        }
        return value is IParameterReferenceOperation reference
            && SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter);
    }

    private static bool Guards(IInvocationOperation call, IParameterSymbol parameter,
        HashSet<ISymbol> aliases)
    {
        var method = call.TargetMethod;
        return (method.Name == "ThrowIfNull"
                    && method.ContainingType.ToDisplayString() == "System.ArgumentNullException"
                || method.Name is "ThrowIfNullOrEmpty" or "ThrowIfNullOrWhiteSpace"
                    && method.ContainingType.ToDisplayString() == "System.ArgumentException")
            && call.Arguments.Any(arg => arg.Parameter?.Ordinal == 0 && RefersTo(arg.Value, parameter, aliases));
    }

    private static bool? NullBranch(IOperation? test, IParameterSymbol parameter)
    {
        if (test is IUnaryOperation { OperatorKind: UnaryOperatorKind.Not } negation)
        {
            return !NullBranch(negation.Operand, parameter);
        }
        if (test is IIsPatternOperation pattern && IsParameter(pattern.Value, parameter))
        {
            return MatchesNull(pattern.Pattern);
        }
        if (test is IBinaryOperation comparison
            && comparison.OperatorKind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals
            && (IsParameter(comparison.LeftOperand, parameter) && IsNull(comparison.RightOperand)
                || IsParameter(comparison.RightOperand, parameter) && IsNull(comparison.LeftOperand)))
        {
            return comparison.OperatorKind == BinaryOperatorKind.Equals;
        }
        if (test is IInvocationOperation call
            && call.TargetMethod.ContainingType.SpecialType == SpecialType.System_String
            && call.TargetMethod.Name is "IsNullOrWhiteSpace" or "IsNullOrEmpty"
            && IsParameter(call.Arguments.FirstOrDefault()?.Value, parameter))
        {
            return true;
        }
        return null;
    }

    private static bool? MatchesNull(IPatternOperation pattern) => pattern switch
    {
        IConstantPatternOperation constant => IsNull(constant.Value),
        INegatedPatternOperation negated => !MatchesNull(negated.Pattern),
        IBinaryPatternOperation { OperatorKind: BinaryOperatorKind.Or } either =>
            MatchesNull(either.LeftPattern) | MatchesNull(either.RightPattern),
        IRecursivePatternOperation or IDeclarationPatternOperation => false,
        _ => null
    };

    private static bool IsNull(IOperation value) => value.ConstantValue is { HasValue: true, Value: null };
}
