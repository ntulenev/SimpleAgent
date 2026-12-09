using SimpleAgent.Models.Documents;

namespace SimpleAgent.Abstractions;

/// <summary>Decodes a selected member of a local ZIP into an existing attachment type.</summary>
public interface IArchiveMemberReader
{
    /// <summary>Opens one indexed member in memory with its file type's input limits.</summary>
    /// <param name="archive">The selected local ZIP snapshot.</param>
    /// <param name="member">An entry from the archive directory.</param>
    /// <param name="token">The task cancellation token.</param>
    Task<Attachment> OpenAsync(ArchiveBundle archive, ArchiveMember member, CancellationToken token);
}
