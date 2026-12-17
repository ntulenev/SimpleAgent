namespace SimpleAgent.Hosting;

/// <summary>Exposes account-scoped identity without requiring a particular chat transport.</summary>
internal interface IProviderIdentitySource
{
    ProviderIdentity Identity { get; }

    /// <summary>Verifies the current owner and resolves a checkpoint model if necessary.</summary>
    /// <param name="token">Cancels interactive verification.</param>
    Task<ProviderIdentity> ResolveIdentityAsync(CancellationToken token);

    /// <summary>Checks an existing login without prompting a background worker.</summary>
    /// <param name="token">Cancels the account check.</param>
    Task<ProviderIdentity?> CheckWorkerAccountAsync(CancellationToken token);
}
