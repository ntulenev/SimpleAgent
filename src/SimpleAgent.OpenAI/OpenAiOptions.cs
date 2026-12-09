namespace SimpleAgent.OpenAI;

/// <summary>Provides the model credentials and the deadline for each Responses API call.</summary>
public sealed class OpenAiOptions
{
    /// <summary>Gets or sets the session's bearer credential.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Gets the requested model ID.</summary>
    public string Model { get; init; } = "gpt-5.4-mini";

    /// <summary>Gets the file transcription model ID.</summary>
    public string TranscriptionModel { get; init; } = "gpt-transcribe";

    /// <summary>Gets the request deadline in seconds.</summary>
    public int TimeoutSeconds { get; init; } = DEFAULT_TIMEOUT_SECONDS;

    /// <summary>The maximum permitted per-turn deadline.</summary>
    public const int MAX_TIMEOUT_SECONDS = 600;
    private const int DEFAULT_TIMEOUT_SECONDS = 120;
}
