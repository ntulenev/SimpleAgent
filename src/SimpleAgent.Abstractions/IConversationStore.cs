using SimpleAgent.Models.Turns;

namespace SimpleAgent.Hosting;

/// <summary>Stores only the last successful provider continuation for an opted-in conversation.</summary>
public interface IConversationStore
{
    /// <summary>Reads the response identifier or starts a new conversation.</summary>
    ResponseId? Load();

    /// <summary>Commits the continuation after a successful run.</summary>
    /// <param name="response">The last completed provider response.</param>
    void Save(ResponseId response);

    /// <summary>Forgets the local continuation without changing provider data.</summary>
    void Reset();
}
