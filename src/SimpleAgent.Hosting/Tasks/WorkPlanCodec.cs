using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using SimpleAgent.Models.Tools;
using static SimpleAgent.Hosting.WorkPlanStep;

namespace SimpleAgent.Hosting;

/// <summary>Maps the planner wire schema to typed steps before applying local task rules.</summary>
internal static class WorkPlanCodec
{
    internal static WorkPlanIssue Issue(Exception error)
    {
        if (error.Data[typeof(WorkPlanIssue)] is WorkPlanIssue issue)
        {
            return issue;
        }
        return error is System.Text.Json.JsonException json
            ? new(WorkPlanIssueCodes.PLAN_JSON, null) { Line = json.LineNumber, Byte = json.BytePositionInLine }
            : new(error is ArgumentException ? WorkPlanIssueCodes.PLAN_STEPS : WorkPlanIssueCodes.INVALID_PLAN, null);
    }

    internal static ImmutableArray<WorkPlanStep> Decode(JsonElement steps, int completed)
    {
        var result = ImmutableArray.CreateBuilder<WorkPlanStep>(steps.GetArrayLength());
        int number = completed + 1;
        foreach (var value in steps.EnumerateArray())
        {
            var step = ReadStep(value, number);
            result.Add(step);
            number += step.Expression is null ? 1 : EXPANDED_STEPS;
        }
        return result.MoveToImmutable();
    }

    private static WorkExpressionInput ReadExpression(JsonElement node, int number)
    {
        const string operation = "operation";
        const string left = "left";
        const string right = "right";
        const int fields = 3;
        const int outerFields = 4;
        const string invalid = "Use approved input filenames and a single nested sum or difference.";
        InvalidDataException Error() => WorkPlanIssue.Invalid(WorkPlanIssueCodes.FORMULA_EXPRESSION, invalid, number);
        try
        {
            var inner = node.GetProperty(left);
            if (node.EnumerateObject().Count() != outerFields || inner.EnumerateObject().Count() != fields
                || !node.GetProperty(operation).ValueEquals(OPERATION_DIVIDE))
            {
                throw Error();
            }
            var op = inner.GetProperty(operation).GetString() switch
            {
                OPERATION_SUBTRACT => ArithmeticOperation.Subtract,
                OPERATION_ADD => ArithmeticOperation.Add,
                _ => throw Error()
            };
            return new(op, inner.GetProperty(left).GetString() ?? throw Error(),
                inner.GetProperty(right).GetString() ?? throw Error(),
                node.GetProperty(right).GetString() ?? throw Error());
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException)
        {
            throw Error();
        }
    }

    private static WorkPlanStep ReadStep(JsonElement value, int number)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw WorkPlanIssue.Invalid(WorkPlanIssueCodes.STEP_SHAPE, "Expected a typed step.", number);
        }
        if (value.TryGetProperty(KIND, out var kind) && kind.ValueKind == JsonValueKind.String
            && kind.ValueEquals(EXPRESSION))
        {
            return new WorkPlanStep { Kind = EXPRESSION, Expression = ReadExpression(value, number) };
        }

        WorkPlanStep step;
        try
        {
            step = value.Deserialize<WorkPlanStep>(_options)!;
        }
        catch (JsonException)
        {
            throw WorkPlanIssue.Invalid(WorkPlanIssueCodes.STEP_SHAPE, "Invalid typed step fields.", number);
        }
        int fields = step.Kind switch
        {
            READ or CALCULATE => INPUT_FIELDS,
            RESEARCH => RESEARCH_FIELDS,
            _ => ANSWER_FIELDS
        };
        if (value.EnumerateObject().Count() != fields)
        {
            throw WorkPlanIssue.Invalid(WorkPlanIssueCodes.STEP_SHAPE, "Unexpected step fields.", number);
        }
        return step;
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
        var operand = new { type = "string", @enum = Operands };
        var operation = new { type = "string", @enum = Operations };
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
                    operation = new { type = "string", @enum = new[] { OPERATION_ADD, OPERATION_SUBTRACT } },
                    left = field,
                    right = field
                }
            };
            variants = [.. variants, Variant(EXPRESSION, new
            {
                operation = new { type = "string", @enum = new[] { OPERATION_DIVIDE } }, left, right = field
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

    private const string KIND = "kind";
    private const string OPERATION_ADD = "add";
    private const string OPERATION_SUBTRACT = "subtract";
    private const string OPERATION_DIVIDE = "divide";
    private const int INPUT_FIELDS = 4;
    private const int RESEARCH_FIELDS = 3;
    private const int ANSWER_FIELDS = 2;
    private const int EXPANDED_STEPS = 2;
    private static readonly JsonSerializerOptions _options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        AllowTrailingCommas = true
    };
    internal static readonly ChatResponseFormat Schema = CreateSchema();
}
