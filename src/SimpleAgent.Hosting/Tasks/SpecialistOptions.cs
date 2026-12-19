using SimpleAgent.OpenAI;

namespace SimpleAgent.Hosting;

/// <summary>Defines one host-controlled model override with an optional dedicated chat endpoint.</summary>
internal sealed class SpecialistOptions
{
    internal OpenAiOptions Apply(OpenAiOptions host) => new()
    {
        Model = Model,
        ChatEndpoint = ChatEndpoint ?? host.ChatEndpoint,
        ChatApiKey = ChatEndpoint is null ? host.ChatApiKey : ChatApiKey,
        ApiKey = ChatEndpoint is null ? host.ApiKey : string.Empty,
        ResearchContextTokens = host.ResearchContextTokens,
        MaxToolResultTokens = host.MaxToolResultTokens,
        TimeoutSeconds = host.TimeoutSeconds
    };

    internal bool IsValid => !string.IsNullOrWhiteSpace(Model) && !Model.Any(char.IsControl)
        && (ChatEndpoint is null ? ChatApiKey is null : Apply(new OpenAiOptions()).IsValidChatEndpoint);

    /// <summary>Gets the model ID.</summary>
    public string Model { get; init; } = string.Empty;

    /// <summary>Gets the optional dedicated Chat Completions base URI.</summary>
    public Uri? ChatEndpoint { get; init; }

    /// <summary>Gets the independent credential for the dedicated endpoint.</summary>
    public string? ChatApiKey { get; init; }
}
