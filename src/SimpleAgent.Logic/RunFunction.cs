using Microsoft.Extensions.AI;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Logic;

/// <summary>Bridges a named framework invocation to the validated tool dispatcher for one model turn.</summary>
internal static class RunFunction
{
    internal static void Bind(RunContext run, AgentTask turn, ICollection<AITool> functions)
    {
        // Never register model-supplied names. Unknown calls still need an ordered error with the original ID.
        foreach (var name in turn.Tools.Append(UNLISTED).Distinct(StringComparer.Ordinal))
        {
            async Task<FunctionResultContent> DispatchAsync(AIFunctionArguments arguments, CancellationToken token)
            {
                var call = Original(arguments);
                if (Binding(turn, call) != name)
                {
                    throw new InvalidDataException("Mismatched framework tool binding.");
                }
                var execution = await run.ExecuteAsync(turn, call, token);
                return new FunctionResultContent(call.Id.Value, execution.Output) { RawRepresentation = execution };
            }

            var function = AIFunctionFactory.Create(DispatchAsync, new AIFunctionFactoryOptions
            {
                Name = name,
                ExcludeResultSchema = true,
                MarshalResult = static (result, _, _) => ValueTask.FromResult(result)
            });
            functions.Add(run.RequiresApproval(name)
                ? new ApprovalRequiredAIFunction(function) : function);
        }
    }

    // Keep the original argument string, including malformed JSON, for the existing tool-specific validators.
    internal static FunctionCallContent Request(AgentTask turn, FunctionCall call) =>
        new(call.Id.Value, Binding(turn, call), new Dictionary<string, object?> { [CALL] = call });

    private static string Binding(AgentTask turn, FunctionCall call) =>
        turn.Tools.Contains(call.Name) ? call.Name : UNLISTED;

    internal static FunctionCall Original(AIFunctionArguments arguments) =>
        arguments.TryGetValue(CALL, out var value) && value is FunctionCall call ? call
            : throw new InvalidDataException("Missing original tool call.");

    private const string CALL = "call";
    private const string UNLISTED = "__unlisted";
}
