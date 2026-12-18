using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Starts the single-window SealBot chat.</summary>
internal partial class App : Application, IDesktopActions
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // A host can supply its own window before the dispatcher starts.
        if (MainWindow is not null)
        {
            base.OnStartup(e);
            return;
        }

        try
        {
            if (File.Exists(_preference) && File.ReadAllText(_preference).Trim() == DARK_THEME)
            {
                ApplyTheme(true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The default palette also works with a read-only profile.
        }
        base.OnStartup(e);
        var conversation = CreateConversation(ChatArchive.Open(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SealBot")));
        MainWindow = new MainWindow(conversation);
        MainWindow.Loaded += async (_, _) => await conversation.RestoreProviderAsync();
        MainWindow.Show();
    }

    internal ConversationViewModel CreateConversation(IChatArchive? archive) =>
        new(feedback => new ChatSession(feedback, new DesktopInputLoader()), this,
            new DispatcherSynchronizationContext(Dispatcher),
            SubscriptionPreferences.Local(null), new SubscriptionAccess(null), archive);

    public IChatLibraryRestorer LibraryRestorer => new ChatLibraryRestorer(Libraries);

    public ILibraryCatalog Libraries { get; } = LibraryCatalog.Local();

    /// <inheritdoc/>
    public IReadOnlyList<string> PickFiles()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Attach files",
            Multiselect = true,
            Filter = "Supported files|*.txt;*.md;*.csv;*.xlsx;*.json;*.pdf;*.docx;*.zip;*.png;*.jpg;*.jpeg;*.mp3;*.wav"
        };
        return dialog.ShowDialog(MainWindow) == true ? dialog.FileNames : [];
    }

    /// <inheritdoc/>
    public string? PickConfiguration()
    {
        var dialog = new OpenFileDialog { Title = "Connect to MCP", Filter = "MCP configuration|*.json" };
        return dialog.ShowDialog(MainWindow) == true ? dialog.FileName : null;
    }

    /// <inheritdoc/>
    public void ToggleTheme()
    {
        ApplyTheme(!IsDark);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_preference)!);
            File.WriteAllText(_preference, IsDark ? DARK_THEME : LIGHT_THEME);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep the selected palette available for this session.
        }
    }

    private void ApplyTheme(bool dark)
    {
        Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri(dark ? "/SealBot;component/Themes/Dark.xaml" : "/SealBot;component/Themes/Light.xaml",
                UriKind.Relative)
        };
        IsDark = dark;
    }

    public bool IsDark { get; private set; }
    private const string DARK_THEME = "dark";
    private const string LIGHT_THEME = "light";
    private static readonly string _preference = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SealBot", "theme.txt");
}
