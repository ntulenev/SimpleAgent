namespace SimpleAgent.Hosting;

/// <summary>Explicit resources and permissions used to create a saved task.</summary>
public sealed record WorkSetup
{
    /// <summary>Gets the optional Deep Research brief for this investigation.</summary>
    public ResearchBrief? Research { get; init; }

    /// <summary>Gets whether to select a local execution strategy before planning.</summary>
    public bool Adaptive { get; init; }
    /// <summary>Gets ordinary attachments.</summary>
    public string[] Files
    {
        get => [.. _files];
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _files = [.. value];
        }
    }

    /// <summary>Gets searchable documents to include in planning and step retrieval.</summary>
    public string[] Knowledge
    {
        get => [.. _knowledge];
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _knowledge = [.. value];
        }
    }

    /// <summary>Gets the directory of an explicitly selected skill.</summary>
    public string? Skill { get; init; }
    /// <summary>Gets the exact manifest approved in a desktop preview.</summary>
    public string? Preview { get; init; }
    /// <summary>Gets the explicitly permitted note profile.</summary>
    public string? Profile { get; init; }
    /// <summary>Gets whether to use the task-only allowlist of MCP tools.</summary>
    public bool Mcp { get; init; }
    /// <summary>Gets whether independent steps may execute concurrently.</summary>
    public bool Parallel { get; init; }
    /// <summary>Gets whether web research is permitted.</summary>
    public bool Web { get; init; }
    /// <summary>Gets whether to stop after planning.</summary>
    public bool PlanOnly { get; init; }
    /// <summary>Gets whether to check each step before committing it.</summary>
    public bool Validate { get; init; }

    internal ProviderIdentity? ProjectOwner { get; init; }
    internal System.Collections.Immutable.ImmutableArray<WorkFile> IndexedSources { get; init; } = [];

    internal IReadOnlyList<string> Inputs => _files;
    internal IReadOnlyList<string> References => _knowledge;

    private readonly System.Collections.Immutable.ImmutableArray<string> _files = [];
    private readonly System.Collections.Immutable.ImmutableArray<string> _knowledge = [];
}
