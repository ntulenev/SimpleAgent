namespace SealBot.Tests;

internal sealed class DesktopFixture : IDesktopActions
{
    public IChatLibraryRestorer LibraryRestorer => new ChatLibraryRestorer(Libraries);
    public ILibraryCatalog Libraries { get; init; } = LibraryCatalog.Local();
    public IReadOnlyList<string> PickFiles() => Files;
    public string? PickConfiguration() => Path;
    public void ToggleTheme() => IsDark = !IsDark;
    public bool IsDark { get; private set; }
    internal string[] Files { get; set; } = [];
    internal string? Path { get; set; }
}
