using SimpleAgent.Skills;

namespace SimpleAgent.Logic;

/// <summary>Loads one explicitly selected instruction file through the framework's skill source.</summary>
public static class SelectedSkill
{
    /// <summary>Reads the exact bounded manifest for local inspection without resolving a model.</summary>
    /// <param name="directory">The explicitly chosen skill directory.</param>
    public static string Preview(string directory) => Default.Preview(directory);

    /// <summary>Validates an inspected desktop manifest through Agent Framework without running the model.</summary>
    /// <param name="directory">The directory selected in the library.</param>
    /// <param name="preview">The exact manifest shown when the library was activated.</param>
    /// <param name="client">The chat provider for the framework skill context.</param>
    /// <param name="token">Cancels discovery and content loading.</param>
    public static Task<string> ResolveAsync(string directory, string preview,
        Microsoft.Extensions.AI.IChatClient client, CancellationToken token) =>
        Default.ResolveAsync(directory, preview, client, token);

    // Direct callers of the original public constructors can still select a skill without a host.
    internal static ISkillLoader Default { get; } = new LocalSkillLoader();
}
