using SimpleAgent.Models.Tasks;
using System.Collections.Immutable;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>A typed calculation over two document inputs, optionally divided by a reused input.</summary>
/// <param name="Operation">First computation requested by the planner.</param>
/// <param name="Left">Input from the first side of the operation.</param>
/// <param name="Right">Input from the second side of the operation.</param>
/// <param name="Divisor">Document input for a subsequent division, when requested.</param>
internal sealed record WorkExpression(ArithmeticOperation Operation, FactId Left, FactId Right, FactId? Divisor)
{
    internal static WorkExpression Read(WorkItem item, ImmutableArray<string> reads, WorkExpressionInput input)
    {
        InvalidDataException Error() => WorkPlanIssue.Invalid(WorkPlanIssueCodes.FORMULA_EXPRESSION,
            "Use approved input filenames and a single nested sum or difference.", READS + 1);

        FactId Field(string name)
        {
            for (int i = 0; i < reads.Length; i++)
            {
                if (WorkDocuments.Binding(item, reads[i]) == name)
                {
                    return FactId.Create(i + 1, 1);
                }
            }
            throw Error();
        }

        var a = Field(input.Left);
        var b = Field(input.Right);
        if (a == b || input.Operation != WorkConstraints.Read(item)?.Dividend)
        {
            throw Error();
        }
        return new(input.Operation, a, b, Field(input.Divisor));
    }

    internal IEnumerable<string> Steps()
    {
        yield return Step(Operation, Left, Right);
        if (Divisor is { } divisor)
        {
            yield return Step(ArithmeticOperation.Divide, FactId.Create(READS + 1, 1), divisor);
        }
    }

    internal static ImmutableArray<string> Compile(WorkItem item, ImmutableArray<string> plan)
    {
        if (item.FixedOperands || !item.Results.IsEmpty || item.Files.Length != READS
            || plan.Length is not (ONE_OPERATION or TWO_OPERATIONS) || item.Skill is not null
            || !item.Notes.IsEmpty || !item.Replies.IsEmpty || item.KnowledgeCount != 0
            || WorkConstraints.Read(item) is not { Result: WorkResultKind.Integer } constraints
            || WorkFinalizer.Unsupported(item.Goal)
            || WorkDocuments.Binding(item, plan[0]) is not { } first
            || WorkDocuments.Binding(item, plan[1]) is not { } second || first == second
            || WorkFormula.Parse(item, plan, READS) is not { } input)
        {
            return plan;
        }
        bool FromFirst(FactId id) => WorkFact.References(1).Contains(id);
        if (FromFirst(input.Left) == FromFirst(input.Right))
        {
            return plan;
        }

        FactId? divisor = null;
        if (constraints.Dividend is { } required)
        {
            if (plan.Length != TWO_OPERATIONS || input.Operation != required
                || WorkFormula.Parse(item, plan, READS + 1) is not { Operation: ArithmeticOperation.Divide } division)
            {
                throw WorkPlanIssue.Invalid(
                    WorkPlanIssueCodes.FORMULA_DIVIDEND, "Compute the requested dividend before division.",
                    READS + 1);
            }
            divisor = constraints.ReusesSubtrahend(item.Goal) ? input.Right : division.Right;
            if (divisor != input.Left && divisor != input.Right)
            {
                throw WorkPlanIssue.Invalid(
                    WorkPlanIssueCodes.FORMULA_DIVISOR, "Identify the divisor in the two input facts.",
                    READS + 1);
            }
        }
        else if (plan.Length != ONE_OPERATION)
        {
            return plan;
        }

        var expression = new WorkExpression(input.Operation, input.Left, input.Right, divisor);
        return [.. plan.Take(READS), .. expression.Steps(), plan[^1]];
    }

    private static string Step(ArithmeticOperation operation, FactId left, FactId right) =>
        $"[calc:{operation.ToString().ToLowerInvariant()} {left.Value} {right.Value}]";

    private const int READS = 2;
    private const int ONE_OPERATION = 4;
    private const int TWO_OPERATIONS = 5;
}
