using SimpleAgent.Skills;

namespace SimpleAgent.Logic;

/// <summary>Loads a selected skill outside a configured host.</summary>
public static class SelectedSkill
{
    /// <summary>Reads the exact bounded manifest for local inspection without resolving a model.</summary>
    /// <param name="directory">The explicitly chosen skill directory.</param>
    public static string Preview(string directory) => LocalSkillLoaderFactory.Create().Preview(directory);

    /// <summary>Validates an inspected desktop manifest through Agent Framework without running the model.</summary>
    /// <param name="directory">The directory selected in the library.</param>
    /// <param name="preview">The exact manifest shown when the library was activated.</param>
    /// <param name="client">The chat provider for the framework skill context.</param>
    /// <param name="token">Cancels discovery and content loading.</param>
    public static Task<string> ResolveAsync(string directory, string preview,
        Microsoft.Extensions.AI.IChatClient client, CancellationToken token) =>
        LocalSkillLoaderFactory.Create().ResolveAsync(directory, preview, client, token);
}
