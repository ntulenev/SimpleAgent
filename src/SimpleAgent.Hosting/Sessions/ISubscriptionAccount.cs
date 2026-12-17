namespace SimpleAgent.Hosting;

/// <summary>Provides account operations and the model catalog for one subscription session.</summary>
internal interface ISubscriptionAccount : IDisposable
{
    /// <summary>Refreshes the current account without interactive sign-in.</summary>
    /// <param name="token">Cancels the account check.</param>
    Task CheckAccountAsync(CancellationToken token);

    /// <summary>Starts interactive sign-in.</summary>
    /// <param name="token">Cancels sign-in.</param>
    Task LoginAsync(CancellationToken token);

    /// <summary>Signs out the current account.</summary>
    /// <param name="token">Cancels sign-out.</param>
    Task LogoutAsync(CancellationToken token);

    /// <summary>Reads available models for this account.</summary>
    /// <param name="token">Cancels model discovery.</param>
    Task<IReadOnlyList<ChatModel>> ModelsAsync(CancellationToken token);

    /// <summary>Reads the remaining usage windows.</summary>
    /// <param name="token">Cancels the limits request.</param>
    Task<IReadOnlyList<ChatLimit>> LimitsAsync(CancellationToken token);

    string? Account { get; }
    string? Plan { get; }
}
