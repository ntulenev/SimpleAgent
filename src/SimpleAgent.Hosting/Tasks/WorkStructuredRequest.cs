using Microsoft.Extensions.AI;
using SimpleAgent.Models.Runs;
using SimpleAgent.OpenAI;

namespace SimpleAgent.Hosting;

/// <summary>Charges each tool-free model request and preserves strict response boundaries.</summary>
internal static class WorkStructuredRequest
{
    internal static async Task<(string? Text, int Messages, int Blocks)> SendAsync(
        IChatClient client, WorkExecution work, string context,
        string instructions, ChatResponseFormat format, CancellationToken token,
        bool reviewing = false)
    {
        int output = reviewing ? (int)Math.Min(REVIEW_LIMIT, work.Item.Budget.Tokens) : OUTPUT_LIMIT;
        if (work.Item.Research?.Team == true)
        {
            int step = work.Item.Results.Length + 1;
            var role = TeamSupervisor.Role(work.Item, step, true, reviewing);
            var remaining = TeamBudget.Remaining(work.Item, step, role);
            TeamBudget.Require(remaining);
            output = (int)Math.Min(output, remaining.Tokens);
        }
        var request = new ChatOptions
        {
            ResponseFormat = format,
            MaxOutputTokens = output
        };
        work.BeginRequest(planning: true, reviewing: reviewing);
        ChatResponse reply;
        try
        {
            reply = await client.GetResponseAsync(
                [new ChatMessage(ChatRole.System, instructions), new ChatMessage(ChatRole.User, context)],
                request, token);
        }
        catch (Exception error) when (error.Data[typeof(FailedUsage)] is FailedUsage usage)
        {
            work.ModelFailed(usage);
            throw;
        }
        work.Record(reply.Usage?.TotalTokenCount, reply.Usage?.InputTokenCount, reply.Usage?.OutputTokenCount, 0, 0);
        if (reply.FinishReason is { } reason && reason != ChatFinishReason.Stop
            || reply.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>().Any())
        {
            throw WorkPlanIssue.Invalid(WorkPlanIssueCodes.PLAN_RESPONSE,
                "The provider returned an incomplete response or a tool call.");
        }
        return PlanningChatClient.ReadPlan(reply);
    }

    private const int REVIEW_LIMIT = 8192;
    private const int OUTPUT_LIMIT = 2_048;
}
