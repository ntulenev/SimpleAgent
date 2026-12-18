using System.Collections.Immutable;
using SimpleAgent.Models.Tasks;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>Compiles a structured planner step to the stable editor and checkpoint format.</summary>
internal sealed record WorkPlanStep
{
    internal static ImmutableArray<string> Compile(ImmutableArray<WorkPlanStep> steps, WorkItem item)
    {
        var pending = ImmutableArray.CreateBuilder<string>();
        var available = item.Evidence.SelectMany(entry => entry.Facts).Select(fact => fact.Key).ToHashSet();
        foreach (var (index, step) in steps.Index())
        {
            int number = item.Results.Length + pending.Count + 1;
            if (step.Expression is { } input)
            {
                if (steps.Length != EXPRESSION_STEPS || number != EXPRESSION_INDEX
                    || !item.Results.IsEmpty || item.FixedOperands || item.Files.Length != DOCUMENTS
                    || WorkConstraints.Read(item) is not { Result: WorkResultKind.Integer, Dividend: not null }
                    || WorkFinalizer.Unsupported(item.Goal) || item.Skill is not null || !item.Notes.IsEmpty
                    || !item.Replies.IsEmpty || item.KnowledgeCount != 0)
                {
                    throw WorkPlanIssue.Invalid(
                        WorkPlanIssueCodes.FORMULA_POSITION, "Use an expression after two file reads.", number);
                }
                var expression = WorkExpression.Read(item, pending.ToImmutable(), input);
                pending.AddRange(expression.Steps());
                continue;
            }
            pending.Add(step.Format(item, number, index + 1 == steps.Length, available));
            if (step.Kind == READ)
            {
                available.UnionWith(WorkFact.References(number));
            }
            else if (step.Kind == CALCULATE)
            {
                available.Add(FactId.Create(number, 1));
            }
        }
        var plan = pending.ToImmutable();
        return WorkExpression.Compile(item, CombineComparison(item, plan));
    }

    private static ImmutableArray<string> CombineComparison(WorkItem item, ImmutableArray<string> plan)
    {
        if (!item.Validate || item.Web || item.ConnectorId is not null || !item.Results.IsEmpty
            || plan.Length < MIN_COMPARISON_STEPS)
        {
            return plan;
        }

        string comparison = plan[^FINAL_PAIR];
        if (WorkGraph.Concurrent(comparison)
            || !plan.Take(plan.Length - FINAL_PAIR).All(step => WorkDocuments.Binding(item, step) is not null)
            || !_comparisonStarts.Any(prefix => comparison.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            return plan;
        }

        // Preserve both instructions and every read index. No later formula can depend on this pair.
        string combined = $"{comparison} {plan[^1]}";
        return combined.Length <= WorkItem.MAX_STEP_LENGTH
            ? plan.RemoveAt(plan.Length - 1).SetItem(plan.Length - FINAL_PAIR, combined)
            : plan;
    }

    private string Format(WorkItem item, int number, bool last, IReadOnlySet<FactId> available)
    {
        if (last != (Kind == ANSWER))
        {
            throw WorkPlanIssue.Invalid(WorkPlanIssueCodes.ANSWER_POSITION, "End the plan with one answer.", number);
        }
        if (Kind == CALCULATE)
        {
            if (!item.Validate || Operation is null || !Operations.Contains(Operation)
                || Instruction is not null || File is not null || Parallel is not null)
            {
                throw WorkPlanIssue.Invalid(
                    WorkPlanIssueCodes.FORMULA_OPERATION, "Use a supported checked operation.", number);
            }
            ValidateOperand(Left, available, number, WorkPlanIssueCodes.FORMULA_LEFT);
            ValidateOperand(Right, available, number, WorkPlanIssueCodes.FORMULA_RIGHT);
            return $"[calc:{Operation} {Left} {Right}]";
        }
        string? text = Instruction?.Trim();
        if (Kind is not (READ or RESEARCH or ANSWER) || string.IsNullOrEmpty(text)
            || Left is not null || Right is not null || Operation is not null
            || (Kind == READ) != (File is not null) || last == Parallel.HasValue
            || text.StartsWith(WorkGraph.PREFIX, StringComparison.Ordinal)
            || text.StartsWith("[file:", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("[calc:", StringComparison.OrdinalIgnoreCase))
        {
            throw WorkPlanIssue.Invalid(
                WorkPlanIssueCodes.STEP_SHAPE, "Check the step fields and omit editor markers.", number);
        }
        if (Parallel == true && (!item.Parallel || number <= item.Results.Length + 1))
        {
            throw WorkPlanIssue.Invalid(
                WorkPlanIssueCodes.PARALLEL_GROUP, "Only group pending independent steps.", number);
        }
        if (File is not null)
        {
            if (!WorkDocuments.Names(item).Contains(File, StringComparer.OrdinalIgnoreCase))
            {
                throw WorkPlanIssue.Invalid(WorkPlanIssueCodes.FILE_BINDING, "Use an approved filename.", number);
            }
            text = $"[file:{File}] {text}";
        }
        return Parallel == true ? WorkGraph.PREFIX + text : text;
    }

    private static void ValidateOperand(string? id, IReadOnlySet<FactId> available, int number, string code)
    {
        if (id is null || !Operands.Contains(id))
        {
            throw WorkPlanIssue.Invalid(code, "Expected a fact ID such as F1.1.", number);
        }
        if (FactId.ParseOrNull(id) is not { } key || !available.Contains(key))
        {
            throw WorkPlanIssue.Invalid(
                WorkPlanIssueCodes.FORMULA_REFERENCE, "Use a fact from an earlier read or calculation.", number);
        }
    }

    internal WorkExpressionInput? Expression { get; init; }
    public required string Kind { get; init; }
    public string? File { get; init; }
    public string? Instruction { get; init; }
    public bool? Parallel { get; init; }
    public string? Operation { get; init; }
    public string? Left { get; init; }
    public string? Right { get; init; }

    internal const string EXPRESSION = "expression";
    internal const int DOCUMENTS = 2;
    private const int EXPRESSION_INDEX = 3;
    private const int EXPRESSION_STEPS = 4;
    private const int FINAL_PAIR = 2;
    private const int MIN_COMPARISON_STEPS = DOCUMENTS + FINAL_PAIR;
    private const int CALCULATION_AND_ANSWER = 2;
    internal const string READ = "read";
    internal const string RESEARCH = "research";
    internal const string CALCULATE = "calculate";
    internal const string ANSWER = "answer";
    private static readonly string[] _comparisonStarts = ["Compare ", "Match ", "Сравни ", "Сопоставь "];
    internal static readonly ImmutableArray<string> Operations =
        [.. Enum.GetNames<ArithmeticOperation>().Select(name => name.ToLowerInvariant())];
    internal static readonly ImmutableArray<string> Operands =
        [.. Enumerable.Range(1, WorkItem.MAX_STEPS - CALCULATION_AND_ANSWER)
            .SelectMany(WorkFact.References).Select(id => id.Value)];
}
