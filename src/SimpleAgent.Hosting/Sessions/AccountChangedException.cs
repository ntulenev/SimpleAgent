namespace SimpleAgent.Hosting;

/// <summary>Stops a request before conversation data reaches a different ChatGPT account.</summary>
internal sealed class AccountChangedException : InvalidOperationException
{
    internal AccountChangedException()
        : base("The ChatGPT account changed. The request was blocked. Start a new conversation to continue.") { }
}
