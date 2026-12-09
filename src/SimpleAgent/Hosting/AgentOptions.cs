namespace SimpleAgent.Hosting;

/// <summary>Holds the validated transport and run limits for one session.</summary>
internal sealed class AgentOptions
{
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gpt-5.4-mini";
    public int MaxTurns { get; set; } = DEFAULT_TURNS;
    public int TimeoutSeconds { get; set; } = DEFAULT_TIMEOUT_SECONDS;

    internal const string SECTION = "SimpleAgent";
    internal const int MAX_TURNS = 20;
    internal const int MAX_TIMEOUT_SECONDS = 600;
    private const int DEFAULT_TURNS = 6;
    private const int DEFAULT_TIMEOUT_SECONDS = 120;
}
