using System.Collections.Immutable;

namespace SealBot.Tests;

internal sealed class DelayedCatalog : ILibraryCatalog
{
    public ImmutableArray<LibraryEntry> Read()
    {
        Started.SetResult();
        if (!Resume.Task.Wait(TimeoutLimit))
        {
            throw new TimeoutException();
        }
        return [];
    }

    public Task<ImmutableArray<LibraryEntry>> SaveAsync(LibraryEntry entry, LibraryEntry? previous,
        CancellationToken token) => throw new NotSupportedException();

    public Task<ImmutableArray<LibraryEntry>> DeleteAsync(LibraryEntry entry, CancellationToken token) =>
        throw new NotSupportedException();

    internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal static readonly TimeSpan TimeoutLimit = TimeSpan.FromSeconds(10);
}
