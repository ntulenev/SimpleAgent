using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace SealBot;

/// <summary>Hosts the live conversation, its attachments, progress and clarification input.</summary>
internal partial class MainWindow : Window
{
    /// <summary>Creates the chat window and connects its input to the agent.</summary>
    public MainWindow()
    {
        InitializeComponent();
        _chat = new ChatSession((label, summary, trace) => Dispatcher.Invoke(() => AddDetail(label, summary, trace)),
            AskAsync);
        ShowServers();
        UpdateThemeButton();
        StateChanged += (_, _) => UpdateWindowButtons();
        RefreshInput();
        Loaded += (_, _) => Composer.Focus();
    }

    private async void SendClick(object sender, RoutedEventArgs e) => await SubmitAsync();

    private void StartNewChat(object sender, RoutedEventArgs e)
    {
        if (_operation is not null || _closing)
        {
            return;
        }

        _chat.ResetConversation();
        _log = null;
        _logGroups.Clear();
        Transcript.Children.Clear();
        TranscriptScroll.ScrollToTop();
        _hasMessages = false;
        _paths.Clear();
        ShowFiles();
        Composer.IsUndoEnabled = false;
        Composer.Clear();
        Composer.IsUndoEnabled = true;
        Connections.Visibility = Visibility.Collapsed;
        RefreshInput();
        Composer.Focus();
    }

    private void SwitchTheme(object sender, RoutedEventArgs e)
    {
        ((App)Application.Current).ToggleTheme();
        UpdateThemeButton();
    }

    private void UpdateThemeButton()
    {
        bool dark = ((App)Application.Current).IsDark;
        ThemeButton.Content = dark ? SUN_GLYPH : MOON_GLYPH;
        string action = dark ? "Switch to light theme" : "Switch to dark theme";
        ThemeButton.ToolTip = action;
        AutomationProperties.SetName(ThemeButton, action);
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

    private async void ComposerKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            await SubmitAsync();
        }
    }

    private async Task SubmitAsync()
    {
        string text = Composer.Text.Trim();
        if (_reply is not null && text.Length != 0 && _operation?.IsCancellationRequested == false)
        {
            AddMessage("You", text, true);
            var pending = _reply;
            _reply = null;
            Composer.Clear();
            RefreshInput();
            pending.TrySetResult(text);
            return;
        }

        if (_operation is not null || text.Length == 0 || _closing)
        {
            return;
        }

        string[] paths = [.. _paths];
        string names = string.Join(" · ", paths.Select(Path.GetFileName));
        AddMessage("You", names.Length == 0 ? text : text + "\n\n📎 " + names, true);
        Composer.Clear();
        _paths.Clear();
        ShowFiles();
        await RunOperationAsync(async token =>
        {
            var answer = await Task.Run(() => _chat.SendAsync(text, paths, token), token);
            AddMessage("SealBot", answer, false);
        });
    }

    private async Task<string> AskAsync(string question, CancellationToken token)
    {
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dispatcher.InvokeAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            AddMessage("SealBot · Clarification", question, false);
            _log = null;
            _reply = pending;
            RefreshInput();
            Connections.Visibility = Visibility.Collapsed;
            Composer.Focus();
        });
        return await pending.Task.WaitAsync(token);
    }

    private async Task RunOperationAsync(Func<CancellationToken, Task> action)
    {
        using var cancel = new CancellationTokenSource();
        _operation = cancel;
        _log = null;
        _runClock.Restart();
        RefreshInput();
        try
        {
            await action(cancel.Token);
            AddDetail("Execution completed", null, "Operation finished.");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            AddDetail("Execution cancelled", null, "Cancellation observed by the active operation.");
            AddMessage("SealBot", "Run stopped.", false);
        }
        catch (Exception ex)
        {
            AddDetail("Execution failed", null, $"{ex.GetType().Name}: {ex.GetBaseException().Message}");
            AddMessage("Error", ex.GetBaseException().Message, false);
        }
        finally
        {
            _reply = null;
            _operation = null;
            _connecting = false;
            RefreshInput();
            if (_closing)
            {
                Close();
            }
            else
            {
                Composer.Focus();
            }
        }
    }

    private void CancelRun(object sender, RoutedEventArgs e)
    {
        AddDetail("Cancellation requested", null, "Stop selected.");
        _operation?.Cancel();
        RefreshInput();
    }

    private void RefreshInput()
    {
        bool busy = _operation is not null;
        bool stopping = _operation?.IsCancellationRequested == true;
        bool waiting = _reply is not null && !stopping;
        Composer.IsReadOnly = busy && !waiting;
        Attach.IsEnabled = !busy;
        Files.IsEnabled = !busy;
        LoadMcp.IsEnabled = !busy;
        Send.Visibility = Visible(!busy || waiting);
        Send.Content = waiting ? "Reply ↑" : "Send ↑";
        Stop.Visibility = Visible(busy);
        Stop.IsEnabled = !stopping;
        NewChat.IsEnabled = !busy && !_closing;
        StatusLabel.Text = stopping ? "Stopping…" : waiting ? "Waiting for your reply" :
            _connecting ? "Connecting to MCP…" : busy ? "SealBot is thinking…" : "Ready";
        Placeholder.Text = waiting ? "Type your reply…" : busy ? "Request in progress…" : "Message SealBot…";
        UpdateComposer();
        UpdateConversationLayout();
        bool thinking = busy && !_connecting && !waiting && !stopping;
        string state = thinking ? (SystemParameters.ClientAreaAnimation ? nameof(Thinking) : nameof(ThinkingStill))
            : nameof(Resting);
        VisualStateManager.GoToElementState(Mascot, state, false);
    }

    private void ComposerChanged(object sender, TextChangedEventArgs e)
    {
        if (IsInitialized)
        {
            UpdateComposer();
        }
    }

    private void UpdateComposer()
    {
        bool empty = string.IsNullOrWhiteSpace(Composer.Text);
        Send.IsEnabled = !empty && !Composer.IsReadOnly;
        Placeholder.Visibility = Visible(Composer.Text.Length == 0);
    }

    private void PickFiles(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Attach files", Multiselect = true,
            Filter = "Supported files|*.txt;*.md;*.csv;*.xlsx;*.json;*.pdf;*.docx;*.zip;*.png;*.jpg;*.jpeg;*.mp3;*.wav"
        };
        if (dialog.ShowDialog(this) == true)
        {
            _paths.AddRange(dialog.FileNames.Except(_paths, StringComparer.OrdinalIgnoreCase));
            ShowFiles();
            Composer.Focus();
        }
    }

    private void ShowFiles()
    {
        Files.Children.Clear();
        foreach (string path in _paths)
        {
            var chip = new Button
            {
                Content = Path.GetFileName(path) + "   ×", ToolTip = "Remove " + path,
                Margin = new Thickness(0, 0, 5, 6)
            };
            chip.SetResourceReference(BackgroundProperty, "Tint");
            chip.Click += (_, _) => { _paths.Remove(path); ShowFiles(); };
            Files.Children.Add(chip);
        }
    }

    private void ToggleConnections(object sender, RoutedEventArgs e) =>
        Connections.Visibility = Visible(Connections.Visibility != Visibility.Visible);

    private async void PickMcp(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Connect to MCP", Filter = "MCP configuration|*.json" };
        if (_operation is not null || dialog.ShowDialog(this) != true)
        {
            return;
        }

        Connections.Visibility = Visibility.Collapsed;
        _connecting = true;
        await RunOperationAsync(async token =>
        {
            await Task.Run(() => _chat.ConnectAsync(dialog.FileName, token), token);
            ShowServers();
            Connections.Visibility = Visibility.Visible;
        });
    }

    private void ShowServers()
    {
        Servers.Children.Clear();
        var connected = _chat.Servers;
        McpCount.Text = $"MCP · {connected?.Count ?? 0}";
        if (connected is null || connected.Count == 0)
        {
            Servers.Children.Add(Label("No servers connected.", "Muted"));
            return;
        }

        foreach (var (name, tools) in connected)
        {
            Servers.Children.Add(Label(name, "Accent", true));
            Servers.Children.Add(Label(tools.Length == 0 ? "No tools available" : string.Join("\n", tools), "Ink"));
        }
    }

    private void AddMessage(string author, string message, bool user)
    {
        _hasMessages = true;
        UpdateConversationLayout();
        var block = new StackPanel();
        block.Children.Add(Label(author, user ? "Muted" : "Accent", true));
        block.Children.Add(new TextBox
        {
            Text = message, IsReadOnly = true, IsUndoEnabled = false, TextWrapping = TextWrapping.Wrap,
            BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            Padding = new Thickness(0), FontSize = 16
        });
        var bubble = new Border
        {
            Child = block, HorizontalAlignment = user ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
            CornerRadius = _messageRadius,
            MaxWidth = user ? MAX_BUBBLE_WIDTH : double.PositiveInfinity, Padding = _messagePadding,
            Margin = _messageMargin
        };
        if (user)
        {
            bubble.SetResourceReference(Border.BackgroundProperty, "Tint");
        }
        Transcript.Children.Add(bubble);
        TranscriptScroll.ScrollToEnd();
    }

    private void AddDetail(string label, string? summary, string description)
    {
        if (_log is null)
        {
            _log = new RunLogBlock { Margin = _logMargin };
            _logGroups.Add(_log);
            Transcript.Children.Add(_log);
        }

        _log.Append(_runClock.Elapsed, label, summary, description);
        _log.Show(ActivityMode.IsChecked == true, TraceMode.IsChecked == true);
        if (_log.Visibility == Visibility.Visible)
        {
            UpdateConversationLayout();
            TranscriptScroll.ScrollToEnd();
        }
    }

    private void DisplayChanged(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized)
        {
            return;
        }
        foreach (var group in _logGroups)
        {
            group.Show(ActivityMode.IsChecked == true, TraceMode.IsChecked == true);
        }
        UpdateConversationLayout();
    }

    private void UpdateConversationLayout()
    {
        bool welcome = _operation is null && !_hasMessages && !_logGroups.Any(group =>
            group.Visibility == Visibility.Visible);
        Welcome.Visibility = Visible(welcome);
        Activity.Visibility = Visible(!welcome);
    }

    private static TextBlock Label(string text, string color, bool bold = false)
    {
        var label = new TextBlock
        {
            Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap,
            Margin = _labelMargin, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, color);
        return label;
    }

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private async void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        e.Cancel = true;
        _closing = true;
        if (_operation is not null)
        {
            _operation.Cancel();
            return;
        }

        if (_disposing)
        {
            return;
        }

        _disposing = true;
        IsEnabled = false;
        try
        {
            await _chat.DisposeAsync();
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(this, ex.Message, "Closing MCP connections", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _disposed = true;
            _ = Dispatcher.BeginInvoke(new Action(Close));
        }
    }

    private const double MAX_BUBBLE_WIDTH = 620;
    private const string SUN_GLYPH = "\uE706";
    private const string MOON_GLYPH = "\uE708";
    private const string MAXIMIZE_GLYPH = "\uE922";
    private const string RESTORE_GLYPH = "\uE923";
    private static readonly CornerRadius _messageRadius = new(14);
    private static readonly Thickness _messagePadding = new(14, 8, 14, 12);
    private static readonly Thickness _messageMargin = new(0, 3, 0, 9);
    private static readonly Thickness _labelMargin = new(0, 3, 0, 4);
    private static readonly Thickness _logMargin = new(14, 0, 14, 10);
    private readonly List<string> _paths = [];
    private readonly List<RunLogBlock> _logGroups = [];
    private readonly Stopwatch _runClock = new();
    private readonly ChatSession _chat;
    private RunLogBlock? _log;
    private bool _hasMessages;
    private TaskCompletionSource<string>? _reply;
    private CancellationTokenSource? _operation;
    private bool _connecting;
    private bool _closing;
    private bool _disposing;
    private bool _disposed;
}
