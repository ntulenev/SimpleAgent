namespace SimpleAgent.OpenAI;

/// <summary>Receives progress details from a streaming Responses API request.</summary>
public interface IResponseProgress
{
    /// <summary>Reports an observed protocol event.</summary>
    /// <param name="name">The event label.</param>
    /// <param name="detail">The event detail.</param>
    void Detail(string name, string detail);
}
