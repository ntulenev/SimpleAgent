using SimpleAgent.Models.Documents;

namespace SimpleAgent.Abstractions;

/// <summary>Owns isolated browser pages and their interaction counts for a single task.</summary>
public interface IInteractiveWebSession : IAsyncDisposable
{
    /// <summary>Applies an ordered set of controls and reads visible evidence from the resulting page.</summary>
    /// <param name="url">The public HTTPS page.</param>
    /// <param name="actions">The clicks and selections to attempt, or none for inspection.</param>
    /// <param name="find">A phrase to match in visible content, or empty for an overview.</param>
    /// <param name="token">Cancels page loading and interactions.</param>
    Task<WebPageExcerpt> ReadAsync(Uri url, IReadOnlyList<PageAction> actions, string find, CancellationToken token);
}
