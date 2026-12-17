using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace SimpleAgent.Build;

/// <summary>Finds the last local assignment on each path leading to an observed use.</summary>
internal static class ReachingValues
{
    internal static IEnumerable<IOperation> Alternatives(OperationAnalysisContext context, IOperation value)
    {
        var seen = new HashSet<SyntaxNode>();
        var pending = new Stack<IOperation>();
        pending.Push(value);
        while (pending.Count > 0)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var next = pending.Pop();
            if (!seen.Add(next.Syntax))
            {
                continue;
            }
            foreach (var source in Of(context, next))
            {
                switch (source)
                {
                    case IConditionalOperation { WhenFalse: { } other } choice:
                        pending.Push(choice.WhenTrue);
                        pending.Push(other);
                        break;
                    case ISwitchExpressionOperation selection:
                        foreach (var arm in selection.Arms)
                        {
                            pending.Push(arm.Value);
                        }
                        break;
                    case ICoalesceOperation fallback:
                        pending.Push(fallback.Value);
                        pending.Push(fallback.WhenNull);
                        break;
                    default:
                        yield return source;
                        break;
                }
            }
        }
    }

    internal static IEnumerable<IOperation> Of(OperationAnalysisContext context, IOperation value) =>
        Of(context.Compilation, context.CancellationToken, value);

    internal static IEnumerable<IOperation> Of(Compilation compilation, CancellationToken token, IOperation value)
    {
        while (value is IConversionOperation conversion)
        {
            value = conversion.Operand;
        }
        if (value is not ILocalReferenceOperation)
        {
            return [value];
        }
        var root = value;
        while (root.Parent is { } parent)
        {
            root = parent;
        }
        var graph = root switch
        {
            IMethodBodyOperation body => ControlFlowGraph.Create(body, token),
            IConstructorBodyOperation ctor => ControlFlowGraph.Create(ctor, token),
            IBlockOperation block => ControlFlowGraph.Create(block, token),
            _ => null
        };
        var origin = graph?.Blocks.FirstOrDefault(block => block.Operations.Any(op =>
            op.Syntax.Span.Contains(value.Syntax.Span)) || block.BranchValue?.Syntax.Span.Contains(value.Syntax.Span)
                == true);
        if (origin is null)
        {
            return Initializer(compilation, token, value);
        }
        var results = new List<IOperation>();
        var paths = new Stack<(BasicBlock Block, IOperation Value, int Before)>();
        var captures = new HashSet<(int Block, CaptureId Id)>();
        var seen = new HashSet<(int, ISymbol, int)>();
        paths.Push((origin, value, value.Syntax.SpanStart));
        while (paths.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var (block, use, before) = paths.Pop();
            while (use is IConversionOperation cast)
            {
                use = cast.Operand;
            }
            if (use is IFlowCaptureReferenceOperation reference)
            {
                if (!captures.Add((block.Ordinal, reference.Id)))
                {
                    continue;
                }
                var capture = block.Operations.SelectMany(op => op.DescendantsAndSelf())
                    .OfType<IFlowCaptureOperation>().LastOrDefault(write => write.Id.Equals(reference.Id));
                if (capture is not null)
                {
                    paths.Push((block, capture.Value, capture.Syntax.SpanStart));
                }
                else
                {
                    foreach (var edge in block.Predecessors.Where(edge => edge.Source.IsReachable))
                    {
                        paths.Push((edge.Source, use, int.MaxValue));
                    }
                }
                continue;
            }
            if (use is not ILocalReferenceOperation local)
            {
                results.Add(use);
                continue;
            }
            if (!seen.Add((block.Ordinal, local.Local, before)))
            {
                continue;
            }
            var assignment = block.Operations.SelectMany(op => op.DescendantsAndSelf())
                .OfType<ISimpleAssignmentOperation>().LastOrDefault(write =>
                    write.Syntax.Span.End <= before && write.Target is ILocalReferenceOperation target
                    && SymbolEqualityComparer.Default.Equals(local.Local, target.Local));
            if (assignment is not null)
            {
                paths.Push((block, assignment.Value, assignment.Syntax.SpanStart));
                continue;
            }
            foreach (var edge in block.Predecessors.Where(edge => edge.Source.IsReachable))
            {
                paths.Push((edge.Source, use, int.MaxValue));
            }
        }
        return results.Count == 0 ? Initializer(compilation, token, value) : results;
    }

    private static IEnumerable<IOperation> Initializer(Compilation compilation,
        CancellationToken token, IOperation value)
    {
        var seen = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
        while (value is ILocalReferenceOperation local && seen.Add(local.Local)
            && local.Local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(token)
                is VariableDeclaratorSyntax { Initializer.Value: { } initializer })
        {
            var model = compilation.GetSemanticModel(initializer.SyntaxTree);
            if (model.GetOperation(initializer, token) is not { } source)
            {
                break;
            }
            value = source;
        }
        return [value];
    }
}
