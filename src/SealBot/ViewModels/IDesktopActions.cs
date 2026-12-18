namespace SealBot;

/// <summary>Supplies native dialogs and palette preferences without coupling commands to a window.</summary>
internal interface IDesktopActions
{
    /// <summary>Returns the selected attachment paths or an empty list on cancellation.</summary>
    IReadOnlyList<string> PickFiles();

    /// <summary>Returns the selected server configuration or null on cancellation.</summary>
    string? PickConfiguration();

    /// <summary>Applies and persists the alternate palette.</summary>
    void ToggleTheme();

    ILibraryCatalog Libraries { get; }
    IChatLibraryRestorer LibraryRestorer { get; }

    bool IsDark { get; }
}
