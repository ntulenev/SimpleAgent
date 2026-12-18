using System.Collections.Immutable;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Manages projects in the same account boundary as local history.</summary>
internal interface IWorkspaceStore
{
    /// <summary>Lists all projects with current chat headers for one account.</summary>
    /// <param name="owner">Current account or endpoint.</param>
    ImmutableArray<ResearchProject> Projects(ProviderIdentity owner);

    /// <summary>Commits a project and its membership in one revision-checked transaction.</summary>
    /// <param name="owner">Current account or endpoint.</param>
    /// <param name="project">New or edited project.</param>
    void SaveProject(ProviderIdentity owner, ResearchProject project);

    /// <summary>Deletes a project without deleting its conversations.</summary>
    /// <param name="owner">Current account or endpoint.</param>
    /// <param name="project">Expected project revision.</param>
    void DeleteProject(ProviderIdentity owner, ResearchProject project);
}
