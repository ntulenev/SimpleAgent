using SimpleAgent.Abstractions;
using System.Collections.Immutable;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;
using SimpleAgent.Skills;

namespace SealBot;

/// <summary>Provides the conversation and connection operations used by the desktop window.</summary>
internal interface IChatSession : IAsyncDisposable
{
    ISubscriptionProvider? Subscription { get; set; }
    ChatLibrary? Library { get; set; }
    ISkillLoader Skills { get; }

    /// <summary>Gets the attachment handlers registered for this conversation.</summary>
    IAttachmentLoader Attachments { get; }
    IMemoryWorkspace Memory { get; }
    ResearchMode Mode { get; set; }

    /// <summary>Starts a new conversation while retaining active tool connections.</summary>
    void ResetConversation();

    /// <summary>Replaces the current tool session after successful discovery.</summary>
    /// <param name="path">The MCP settings file.</param>
    /// <param name="token">Cancels discovery.</param>
    Task ConnectAsync(string path, CancellationToken token);

    /// <summary>Runs a user message with the selected attachments.</summary>
    /// <param name="text">The submitted question.</param>
    /// <param name="paths">Local attachment paths.</param>
    /// <param name="token">Cancels the run.</param>
    Task<string> SendAsync(string text, IReadOnlyList<string> paths, CancellationToken token);

    IReadOnlyDictionary<string, ImmutableArray<string>>? Servers { get; }
}
