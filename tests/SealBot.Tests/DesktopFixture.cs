using SimpleAgent.Hosting;

namespace SealBot.Tests;

internal sealed class DesktopFixture : IDesktopActions
{
    internal static IDesktopInputLoader Inputs { get; } = new DesktopInputLoader();

    internal static ConversationViewModel Create(Func<IChatFeedback, IChatSession> createSession,
        IDesktopActions desktop, SynchronizationContext context, string? folder = null,
        Func<CodexChat>? createChat = null, IChatArchive? archive = null) =>
        new(createSession, desktop, context, SubscriptionPreferences.Local(folder),
            new SubscriptionAccess(createChat), archive);

    public IChatLibraryRestorer LibraryRestorer => new ChatLibraryRestorer(Libraries);
    public ILibraryCatalog Libraries { get; init; } = LibraryCatalog.Local();
    public IReadOnlyList<string> PickFiles() => Files;
    public string? PickConfiguration() => Path;
    public void ToggleTheme() => IsDark = !IsDark;
    public bool IsDark { get; private set; }
    internal string[] Files { get; set; } = [];
    internal string? Path { get; set; }
}
