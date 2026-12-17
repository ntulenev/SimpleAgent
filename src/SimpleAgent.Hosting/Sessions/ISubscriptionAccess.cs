namespace SimpleAgent.Hosting;

/// <summary>Creates independent account sessions and providers for a desktop subscription.</summary>
internal interface ISubscriptionAccess
{
    /// <summary>Opens a disposable session for account and catalog requests.</summary>
    ISubscriptionAccount Open();

    /// <summary>Creates a provider with the selected model preferences.</summary>
    /// <param name="model">Optional model selection.</param>
    /// <param name="effort">Optional reasoning effort.</param>
    ISubscriptionProvider CreateProvider(string? model = null, string? effort = null);
}
