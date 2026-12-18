using System.Collections.Immutable;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Skills;

namespace SealBot;

/// <summary>Provides the conversation and connection operations used by the desktop window.</summary>
internal interface IChatSession : IAsyncDisposable
{
    LibraryReport? Retrieval => null;
    ImmutableArray<KnowledgePassage> LibraryPassages => [];
    ILibraryEmbeddings? Embeddings => null;
    ProviderIdentity ApiIdentity { get; }
    ImmutableArray<string> Sources { get; }

    /// <summary>Clears live context and bypasses the shared named checkpoint for this chat.</summary>
    /// <param name="context">Visible messages to supply once, or null for a blank temporary conversation.</param>
    void BeginLocalChat(string? context);

    ImmutableArray<ChatFile> LocalFiles { get; set; }
    bool RetainFiles { get; set; }
    string? ProjectMemory { get; set; }
    int? ContextWindow { get; }
    int AutoCompactPercent { get; }

    /// <summary>Replaces the next continuation without losing active files, skills or research settings.</summary>
    /// <param name="reference">Visible messages and excerpts encoded as data.</param>
    void ReplaceContext(string reference);

    ISubscriptionProvider? Subscription { get; set; }
    ChatLibrary? Library { get; set; }
    ISkillLoader Skills { get; }
    IDesktopInputLoader Inputs { get; }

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
