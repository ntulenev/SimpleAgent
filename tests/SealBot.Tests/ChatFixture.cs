using System.Collections.Immutable;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Skills;

namespace SealBot.Tests;

internal sealed class ChatFixture : IChatSession
{
    public IDesktopInputLoader Inputs => DesktopFixture.Inputs;
    public IAttachmentLoader Attachments => SimpleAgent.Hosting.AgentHost.StandaloneAttachments;
    public ISkillLoader Skills { get; } = SkillFixture.Loader;

    public SimpleAgent.Hosting.ISubscriptionProvider? Subscription { get; set; }
    public ChatLibrary? Library { get; set; }
    public SimpleAgent.Hosting.IMemoryWorkspace Memory { get; } = new MemoryFixture();
    public ResearchMode Mode { get; set; }

    internal ConversationViewModel CreateModel(DesktopFixture desktop, IChatArchive? archive = null,
        string? folder = null) => DesktopFixture.Create(feedback =>
    {
        Feedback = feedback;
        return this;
    }, desktop, new SynchronizationContext(), folder, archive: archive);

    public SimpleAgent.Hosting.ProviderIdentity ApiIdentity => new("responses", "fixture");
    public ImmutableArray<KnowledgePassage> LibraryPassages { get; set; } = [];
    public ImmutableArray<string> Sources { get; set; } = [];
    public string? Restored { get; private set; }
    public ImmutableArray<ChatFile> LocalFiles { get; set; } = [];
    public bool RetainFiles { get; set; }
    public string? ProjectMemory { get; set; }
    public int? ContextWindow { get; init; }
    public int AutoCompactPercent { get; init; } = 80;
    public void ReplaceContext(string reference) => Restored = reference;
    public void BeginLocalChat(string? context)
    {
        Restored = context;
        LocalFiles = [];
    }
    public void ResetConversation() => Resets++;


    public Task ConnectAsync(string path, CancellationToken token)
    {
        if (path == "invalid.json")
        {
            throw new InvalidOperationException("Bad configuration");
        }
        Servers = new Dictionary<string, ImmutableArray<string>> { ["Research"] = ["read", "list"] };
        return Task.CompletedTask;
    }

    public async Task<string> SendAsync(string text, IReadOnlyList<string> paths, CancellationToken token)
    {
        if (paths.Count > 0)
        {
            LocalFiles = RetainFiles ? await Inputs.CaptureAsync(paths, token) : [];
        }
        Requests.Add((text, paths.ToArray()));
        Feedback.Report("Model", "Thinking", "Turn 1");
        if (Clarify)
        {
            var reply = Feedback.AskAsync("Which day?", token);
            using var registration = FailCancellation
                ? token.Register(() => throw new InvalidOperationException("Cancellation failed"))
                : default;
            Asked.TrySetResult();
            try
            {
                return await reply;
            }
            finally
            {
                Ended = true;
            }
        }
        return "Done";
    }

    public ValueTask DisposeAsync()
    {
        Disposals++;
        DisposedAfterReply = Ended;
        return ValueTask.CompletedTask;
    }

    public IReadOnlyDictionary<string, ImmutableArray<string>>? Servers { get; private set; }
    internal IChatFeedback Feedback { get; private set; } = null!;
    internal List<(string Text, string[] Files)> Requests { get; } = [];
    internal bool FailCancellation { get; init; }
    internal bool Clarify { get; init; }
    internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal bool Ended { get; private set; }
    internal bool DisposedAfterReply { get; private set; }
    internal int Disposals { get; private set; }
    internal int Resets { get; private set; }
}
