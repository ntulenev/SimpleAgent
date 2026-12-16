using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>Compiles a structured planner step to the stable editor and checkpoint format.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record WorkPlanStep
{
    internal static ImmutableArray<string> Compile(JsonElement steps, WorkItem item)
    {
        var pending = ImmutableArray.CreateBuilder<string>();
        var available = item.Evidence.SelectMany(entry => entry.Facts).Select(fact => fact.Id)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var (index, value) in steps.EnumerateArray().Index())
        {
            int number = item.Results.Length + pending.Count + 1;
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty(KIND, out var kind)
                && kind.ValueKind == JsonValueKind.String && kind.GetString() == EXPRESSION)
            {
                if (steps.GetArrayLength() != EXPRESSION_STEPS || number != EXPRESSION_INDEX
                    || !item.Results.IsEmpty || item.FixedOperands || item.Files.Length != DOCUMENTS
                    || WorkConstraints.Read(item) is not { Result: WorkResultKind.Integer, Dividend: not null }
                    || WorkFinalizer.Unsupported(item.Goal) || item.Skill is not null || !item.Notes.IsEmpty
                    || !item.Replies.IsEmpty || item.KnowledgeCount != 0)
                {
                    throw WorkPlanIssue.Invalid("formula_position", "Use an expression after two file reads.", number);
                }
                var expression = WorkExpression.Read(item, pending.ToImmutable(), value);
                pending.AddRange(expression.Steps());
                continue;
            }
            var step = ReadStep(value, number);
            pending.Add(step.Format(item, number, index + 1 == steps.GetArrayLength(), available));
            if (step.Kind == READ)
            {
                available.UnionWith(WorkFact.References(number));
            }
            else if (step.Kind == CALCULATE)
            {
                available.Add(WorkFact.Reference(number, 1));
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

    private static WorkPlanStep ReadStep(JsonElement value, int number)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw WorkPlanIssue.Invalid("step_shape", "Expected a typed step.", number);
        }
        WorkPlanStep step;
        try
        {
            step = value.Deserialize<WorkPlanStep>(_options)!;
        }
        catch (JsonException)
        {
            throw WorkPlanIssue.Invalid("step_shape", "Invalid typed step fields.", number);
        }
        int fields = step.Kind switch
        {
            READ or CALCULATE => INPUT_FIELDS,
            RESEARCH => RESEARCH_FIELDS,
            _ => ANSWER_FIELDS
        };
        if (value.EnumerateObject().Count() != fields)
        {
            throw WorkPlanIssue.Invalid("step_shape", "Unexpected step fields.", number);
        }
        return step;
    }

    private string Format(WorkItem item, int number, bool last, HashSet<string> available)
    {
        if (last != (Kind == ANSWER))
        {
            throw WorkPlanIssue.Invalid("answer_position", "End the plan with one answer.", number);
        }
        if (Kind == CALCULATE)
        {
            if (!item.Validate || Operation is null || !_operations.Contains(Operation)
                || Instruction is not null || File is not null || Parallel is not null)
            {
                throw WorkPlanIssue.Invalid("formula_operation", "Use a supported checked operation.", number);
            }
            ValidateOperand(Left, available, number, "formula_left");
            ValidateOperand(Right, available, number, "formula_right");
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
            throw WorkPlanIssue.Invalid("step_shape", "Check the step fields and omit editor markers.", number);
        }
        if (Parallel == true && (!item.Parallel || number <= item.Results.Length + 1))
        {
            throw WorkPlanIssue.Invalid("parallel_group", "Only group pending independent steps.", number);
        }
        if (File is not null)
        {
            if (!WorkDocuments.Names(item).Contains(File, StringComparer.OrdinalIgnoreCase))
            {
                throw WorkPlanIssue.Invalid("file_binding", "Use an approved filename.", number);
            }
            text = $"[file:{File}] {text}";
        }
        return Parallel == true ? WorkGraph.PREFIX + text : text;
    }

    private static void ValidateOperand(string? id, HashSet<string> available, int number, string code)
    {
        if (id is null || !_operands.Contains(id))
        {
            throw WorkPlanIssue.Invalid(code, "Expected a fact ID such as F1.1.", number);
        }
        if (!available.Contains(id))
        {
            throw WorkPlanIssue.Invalid("formula_reference", "Use a fact from an earlier read or calculation.", number);
        }
    }

    private static object Variant(string kind, object fields)
    {
        var properties = new Dictionary<string, object> { [KIND] = new { type = "string", @enum = new[] { kind } } };
        foreach (var field in JsonSerializer.SerializeToElement(fields).EnumerateObject())
        {
            properties.Add(field.Name, field.Value);
        }
        return new { type = "object", properties, required = properties.Keys.ToArray(), additionalProperties = false };
    }

    private static ChatResponseFormat CreateSchema(string[]? names = null)
    {
        var text = new { type = "string" };
        var flag = new { type = "boolean" };
        var operand = new { type = "string", @enum = _operands };
        var operation = new { type = "string", @enum = _operations };
        object[] variants =
        [
            Variant(READ, new { file = text, instruction = text, parallel = flag }),
            Variant(RESEARCH, new { instruction = text, parallel = flag }),
            Variant(CALCULATE, new { operation, left = operand, right = operand }),
            Variant(ANSWER, new { instruction = text })
        ];
        if (names is not null)
        {
            var field = new { type = "string", @enum = names };
            var left = new
            {
                type = "object",
                additionalProperties = false,
                required = new[] { "operation", "left", "right" },
                properties = new
                {
                    operation = new { type = "string", @enum = new[] { "add", "subtract" } },
                    left = field,
                    right = field
                }
            };
            variants = [.. variants, Variant(EXPRESSION, new
            {
                operation = new { type = "string", @enum = new[] { "divide" } }, left, right = field
            })];
        }
        return ChatResponseFormat.ForJsonSchema(JsonSerializer.SerializeToElement(new
        {
            type = "object",
            additionalProperties = false,
            required = new[] { "steps" },
            properties = new { steps = new { type = "array", items = new { anyOf = variants } } }
        }), "research_steps");
    }

    internal static ChatResponseFormat SchemaFor(WorkItem item) =>
        item.Files.Length == DOCUMENTS && item.Results.IsEmpty && !item.FixedOperands && item.Skill is null
        && item.Notes.IsEmpty && item.Replies.IsEmpty && item.KnowledgeCount == 0
            && !WorkFinalizer.Unsupported(item.Goal)
        && WorkConstraints.Read(item) is { Result: WorkResultKind.Integer, Dividend: not null }
            ? CreateSchema([.. WorkDocuments.Names(item)]) : Schema;

    public required string Kind { get; init; }
    public string? File { get; init; }
    public string? Instruction { get; init; }
    public bool? Parallel { get; init; }
    public string? Operation { get; init; }
    public string? Left { get; init; }
    public string? Right { get; init; }

    private const string EXPRESSION = "expression";
    private const int DOCUMENTS = 2;
    private const int EXPRESSION_INDEX = 3;
    private const int EXPRESSION_STEPS = 4;
    private const int FINAL_PAIR = 2;
    private const int MIN_COMPARISON_STEPS = DOCUMENTS + FINAL_PAIR;
    private const int INPUT_FIELDS = 4;
    private const int RESEARCH_FIELDS = 3;
    private const int ANSWER_FIELDS = 2;
    private const int CALCULATION_AND_ANSWER = 2;
    private const string KIND = "kind";
    private const string READ = "read";
    private const string RESEARCH = "research";
    private const string CALCULATE = "calculate";
    private const string ANSWER = "answer";
    private static readonly JsonSerializerOptions _options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        AllowTrailingCommas = true
    };
    private static readonly string[] _comparisonStarts = ["Compare ", "Match ", "Сравни ", "Сопоставь "];
    private static readonly string[] _operations =
        [.. Enum.GetNames<ArithmeticOperation>().Select(name => name.ToLowerInvariant())];
    private static readonly string[] _operands =
        [.. Enumerable.Range(1, WorkItem.MAX_STEPS - CALCULATION_AND_ANSWER).SelectMany(WorkFact.References)];
    internal static readonly ChatResponseFormat Schema = CreateSchema();
}
