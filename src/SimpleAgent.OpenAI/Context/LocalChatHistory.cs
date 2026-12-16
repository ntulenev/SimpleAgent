using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Keeps independent histories alive only while their opaque continuation objects are in use.</summary>
internal sealed class LocalChatHistory
{
    internal List<ChatMessage> Prepare(ResponseId? previous, IList<ChatMessage> messages)
    {
        List<ChatMessage> history = [];
        if (previous is not null)
        {
            if (!_snapshots.TryGetValue(previous, out var snapshot))
            {
                throw new InvalidOperationException("This chat continuation belongs to another session.");
            }
            history.AddRange(snapshot);
        }
        foreach (var message in messages)
        {
            // Developer guidance is system context on providers without a developer role.
            history.Add(message.Role.Value == DEVELOPER ? new ChatMessage(ChatRole.System, message.Text) : message);
        }
        return history;
    }

    internal ModelTurn Complete(List<ChatMessage> history, ChatResponse reply, bool structured, string? prefix)
    {
        // Chat providers can omit identifiers or reuse the same value across requests.
        reply.ConversationId = Guid.NewGuid().ToString("N");
        if (structured)
        {
            // Decoded here because provider search metadata makes FromResponse treat the text as final.
            reply.Messages = [new ChatMessage(ChatRole.Assistant, EvaluationAnswerFormat.Decode(reply.Text))];
        }
        var turn = ResearchTurn.FromResponse(reply, structured: false, prefix);
        _snapshots.Add(turn.Id, [.. history, .. reply.Messages]);
        return turn;
    }

    private const string DEVELOPER = "developer";
    private readonly ConditionalWeakTable<ResponseId, ChatMessage[]> _snapshots = new();
}
