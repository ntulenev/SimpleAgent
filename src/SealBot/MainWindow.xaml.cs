using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;

namespace SealBot;

/// <summary>Hosts the bound chat and manages native window, keyboard, focus and scrolling behavior.</summary>
internal partial class MainWindow : Window
{
    internal MainWindow(ConversationViewModel conversation)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        InitializeComponent();
        _conversation = conversation;
        DataContext = conversation;
        conversation.FocusRequested += selectAll => Dispatcher.InvokeAsync(() => FocusComposer(selectAll));
        conversation.DraftReset += ResetEditor;
        conversation.ContextRequested += () =>
            new ContextWindow { DataContext = conversation, Owner = this }.ShowDialog();
        conversation.MemoryRequested += model => new MemoryWindow(model) { Owner = this }.ShowDialog();
        conversation.LibraryRequested += model => new LibraryWindow(model) { Owner = this }.ShowDialog();
        conversation.TasksRequested += OpenTasks;
        conversation.History.Confirm += message => MessageBox.Show(this, message, "Chat history",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        conversation.History.ExportPath += ExportPath;
        conversation.History.WorkspaceRequested += model => new WorkspaceWindow(model) { Owner = this }.ShowDialog();
        StateChanged += (_, _) => UpdateWindowButtons();
        Subscription.ModeChanged += ArrangeHeader;
        SizeChanged += (_, _) => ArrangeHeader();
        HistoryPanel.IsVisibleChanged += (_, _) => ArrangeHeader();
        ArrangeHeader();
        Loaded += (_, _) => Composer.Focus();
    }

    private string? ExportPath()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export conversation to a new file",
            DefaultExt = ".md",
            Filter = "Markdown document|*.md",
            FileName = "Conversation.md"
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void ArrangeHeader()
    {
        HistoryColumn.Width = new GridLength(HistoryPanel.IsVisible && ActualWidth >= MinWidth + HistoryPanel.Width
            ? HistoryPanel.Width : 0);
        bool chat = !_conversation.ApiMode;
        Brand.Visibility = Visible(!chat || ActualWidth >= BRAND_WIDTH);
        DisplayModes.Visibility = Visible(ActualWidth >= (chat ? CHAT_HEADER_WIDTH : FULL_HEADER_WIDTH));
    }

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private async void OpenTasks()
    {
        try
        {
            if (_desk is null)
            {
                _desk = new TaskDesk(_conversation.Libraries, _conversation.TaskProviderAsync);
                await _desk.StartAsync(CancellationToken.None);
                _desk.Model.PropertyChanged += (_, _) => _conversation.SetTaskActivity(!_desk.Model.Idle);
            }
            await _conversation.History.BindResearchAsync(_desk.Model);
            var dialog = new TasksWindow(_desk.Model, _desk.Skills, _desk.Attachments, _conversation.Inputs)
            {
                Owner = this
            };
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Research tasks", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void FocusComposer(bool selectAll)
    {
        Composer.Focus();
        if (selectAll)
        {
            Composer.SelectAll();
        }
    }

    private void ResetEditor()
    {
        Composer.IsUndoEnabled = false;
        Composer.IsUndoEnabled = true;
    }

    private void UpdateWindowButtons()
    {
        bool maximized = WindowState == WindowState.Maximized;
        MaximizeButton.Content = maximized ? RESTORE_GLYPH : MAXIMIZE_GLYPH;
        string action = maximized ? "Restore" : "Maximize";
        MaximizeButton.ToolTip = action;
        AutomationProperties.SetName(MaximizeButton, action);
    }

    private void MinimizeWindow(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void ToggleMaximized(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            SystemCommands.RestoreWindow(this);
        }
        else
        {
            SystemCommands.MaximizeWindow(this);
        }
    }

    private void CloseWindow(object sender, RoutedEventArgs e) => Close();

    private void ComposerKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            _conversation.Send.Execute(null);
        }
    }

    private async void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        e.Cancel = true;
        if (_disposing)
        {
            return;
        }

        _disposing = true;
        IsEnabled = false;
        try
        {
            try
            {
                if (_desk is not null)
                {
                    await _desk.DisposeAsync();
                }
            }
            finally
            {
                await _conversation.DisposeAsync();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Closing MCP connections", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _disposed = true;
            _ = Dispatcher.BeginInvoke(new Action(Close));
        }
    }

    private const int FULL_HEADER_WIDTH = 940;
    private const int CHAT_HEADER_WIDTH = 1160;
    private const int BRAND_WIDTH = 915;
    private const string MAXIMIZE_GLYPH = "\uE922";
    private const string RESTORE_GLYPH = "\uE923";
    private readonly ConversationViewModel _conversation;
    private TaskDesk? _desk;
    private bool _disposing;
    private bool _disposed;
}
