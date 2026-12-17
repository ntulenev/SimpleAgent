using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.AI;
using SimpleAgent.OpenAI;

namespace SimpleAgent.Hosting;

/// <summary>Identifies the provider, model selection and optional verified owner of a conversation.</summary>
/// <param name="Provider">Provider name or compatible endpoint URI.</param>
/// <param name="Model">Selected model or the existing worker default marker.</param>
/// <param name="AccountId">Hashed Codex account identifier, once authenticated.</param>
internal sealed record ProviderIdentity(string Provider, string Model, string? AccountId = null)
{
    internal static ProviderIdentity From(IChatClient client, OpenAiOptions options) =>
        client.GetService<IProviderIdentitySource>()?.Identity ?? Api(options);

    internal static ProviderIdentity Api(OpenAiOptions options)
    {
        if (options.UseCodex)
        {
            throw new InvalidOperationException("The configured Codex client is unavailable.");
        }
        return new(options.ChatEndpoint?.AbsoluteUri ?? RESPONSES, options.Model);
    }

    internal static ProviderIdentity Codex(string? model, string? accountId) =>
        new(CODEX, model ?? CODEX_DEFAULT, accountId);

    internal static string AccountKey(string account) => Hash(account);

    private static string Hash(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    internal string PlanningDirectory(string root) => Provider switch
    {
        // The old shared directory can contain history from either provider.
        RESPONSES => Path.Combine(root, RESPONSES),
        CODEX => Path.Combine(root, CODEX, AccountId ?? throw new InvalidOperationException("Sign in to open a plan.")),
        _ => Path.Combine(root, "chat", Hash(Provider))
    };

    private const string RESPONSES = "responses";
    internal const string CODEX = "codex";
    private const string CODEX_DEFAULT = "codex-default";
}
