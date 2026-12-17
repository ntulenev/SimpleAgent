using Microsoft.Extensions.AI;
using SimpleAgent.Abstractions;

namespace SimpleAgent.Hosting;

/// <summary>Combines account binding and model selection for a desktop or CLI subscription.</summary>
internal interface ISubscriptionProvider : IChatClient, ITranscriptionClient, IProviderIdentitySource
{
    bool Checkpoint { get; }
    string? Model { get; set; }
    string? Effort { get; set; }
    TimeSpan Timeout { get; set; }

    /// <summary>Pins an authenticated owner for subsequent requests.</summary>
    /// <param name="account">Verified account identifier.</param>
    void BindAccount(string account);

    /// <summary>Releases the account binding when a conversation is cleared.</summary>
    void ResetAccount();
}
