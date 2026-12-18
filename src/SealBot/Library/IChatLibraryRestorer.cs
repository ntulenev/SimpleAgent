namespace SealBot;

/// <summary>Resolves a previously approved library against the current local catalog.</summary>
internal interface IChatLibraryRestorer
{
    /// <summary>Returns the verified selection or null when the user needs to review it again.</summary>
    /// <param name="settings">Name and fingerprint from the saved turn.</param>
    /// <param name="session">The selected provider's attachment and skill adapters.</param>
    /// <param name="token">Cancels loading during shutdown.</param>
    Task<ChatLibrary?> RestoreAsync(ChatSettings settings, IChatSession session, CancellationToken token);
}
