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

    /// <summary>Loads member transcripts and evidence for a reviewed project revision.</summary>
    /// <param name="owner">Current account or endpoint.</param>
    /// <param name="project">Expected project and member revisions.</param>
    ResearchSnapshot Capture(ProviderIdentity owner, ResearchProject project);

    /// <summary>Exports a reviewed revision with its notebook, answers and citation evidence.</summary>
    /// <param name="owner">Current account or endpoint.</param>
    /// <param name="project">Expected project revision and members.</param>
    /// <param name="path">Destination of a new report.</param>
    void ExportProject(ProviderIdentity owner, ResearchProject project, string path);

    /// <summary>Deletes a project without deleting its conversations.</summary>
    /// <param name="owner">Current account or endpoint.</param>
    /// <param name="project">Expected project revision.</param>
    void DeleteProject(ProviderIdentity owner, ResearchProject project);
}
