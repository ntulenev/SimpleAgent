using System.Collections.Immutable;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Provides owner-scoped access to saved desktop conversations.</summary>
internal interface IChatArchive
{
    bool Enabled { get; set; }
    /// <summary>Lists matching conversations with pinned entries first.</summary>
    /// <param name="owner">Selected provider and account.</param>
    /// <param name="archived">Whether to list archived chats.</param>
    /// <param name="query">Title or full-text search terms.</param>
    ImmutableArray<ChatHeader> List(ProviderIdentity owner, bool archived, string query);
    /// <summary>Loads a consistent snapshot of a chat at the selected revision.</summary>
    /// <param name="owner">Selected provider and account.</param>
    /// <param name="chat">Expected chat revision.</param>
    /// <param name="through">Last exchange to read, counting from one, or null for all.</param>
    SavedChat Read(ProviderIdentity owner, ChatHeader chat, int? through = null);
    /// <summary>Commits a completed exchange and advances its chat revision atomically.</summary>
    /// <param name="owner">Selected provider and account.</param>
    /// <param name="current">Existing chat or null to start a new one.</param>
    /// <param name="turn">Question and final visible response.</param>
    /// <param name="origin">Existing prefix for a new branch, if any.</param>
    ChatHeader Append(ProviderIdentity owner, ChatHeader? current, ChatExchange turn,
        ChatOrigin? origin = null);
    /// <summary>Clones a confirmed conversation into an independent provider scope.</summary>
    /// <param name="from">Source owner.</param>
    /// <param name="to">Explicitly selected destination.</param>
    /// <param name="chat">Expected chat revision.</param>
    ChatHeader Copy(ProviderIdentity from, ProviderIdentity to, ChatHeader chat);
    /// <summary>Persists compaction preferences against the expected chat revision.</summary>
    /// <param name="owner">Current account or endpoint.</param>
    /// <param name="chat">Expected chat revision.</param>
    /// <param name="selection">The retained prefix and pinned positions.</param>
    ChatHeader SelectContext(ProviderIdentity owner, ChatHeader chat, ChatSelection selection);

    /// <summary>Updates the display settings of the selected chat.</summary>
    /// <param name="owner">Selected provider and account.</param>
    /// <param name="chat">Expected chat revision.</param>
    /// <param name="title">New display title.</param>
    /// <param name="pinned">Whether to prioritize this chat.</param>
    /// <param name="archived">Whether to hide it from recent chats.</param>
    ChatHeader Edit(ProviderIdentity owner, ChatHeader chat, string title, bool pinned, bool archived);
    /// <summary>Releases saved attachments for one chat without deleting messages.</summary>
    /// <param name="owner">Selected account or endpoint.</param>
    /// <param name="chat">Expected chat revision.</param>
    void ForgetFiles(ProviderIdentity owner, ChatHeader chat);

    /// <summary>Removes a local conversation and all its messages.</summary>
    /// <param name="owner">Selected provider and account.</param>
    /// <param name="chat">Expected chat revision.</param>
    void Delete(ProviderIdentity owner, ChatHeader chat);
    /// <summary>Writes an independent Markdown snapshot without replacing an existing file.</summary>
    /// <param name="owner">Selected provider and account.</param>
    /// <param name="chat">Expected chat revision.</param>
    /// <param name="path">New Markdown destination.</param>
    void Export(ProviderIdentity owner, ChatHeader chat, string path);
}
