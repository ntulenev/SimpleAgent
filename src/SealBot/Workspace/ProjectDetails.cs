namespace SealBot;

/// <summary>Holds the user's explicitly saved project context, separate from profile memory.</summary>
internal sealed record ProjectDetails
{
    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Memory);
        if (Memory.Length > MAX_MEMORY)
        {
            throw new ArgumentException("Project memory exceeds the allowed length.");
        }
    }

    public string Memory { get; init; } = string.Empty;

    internal const int MAX_MEMORY = 2000;
}
