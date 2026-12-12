using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using SealBot.Answers;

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

    private void UseExample(object sender, RoutedEventArgs e)
    {
        if (Composer.Text.Length == 0 && sender is Button { Tag: string question })
        {
            Composer.Text = question;
            Composer.SelectAll();
            Composer.Focus();
        }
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
            AddMessage("You", text, MessageKind.User);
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
        AddMessage("You", names.Length == 0 ? text : text + "\n\n📎 " + names, MessageKind.User);
        Composer.Clear();
        _paths.Clear();
        ShowFiles();
        await RunOperationAsync(async token =>
        {
            var answer = await Task.Run(() => _chat.SendAsync(text, paths, token), token);
            AddMessage("SealBot", answer, MessageKind.Answer, text);
        });
    }

    private async Task<string> AskAsync(string question, CancellationToken token)
    {
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dispatcher.InvokeAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            AddMessage("SealBot · Clarification", question);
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
            AddMessage("SealBot", "Run stopped.");
        }
        catch (Exception ex)
        {
            AddDetail("Execution failed", null, $"{ex.GetType().Name}: {ex.GetBaseException().Message}");
            AddMessage("SealBot", ex.GetBaseException().Message, MessageKind.Error);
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
        string action = waiting ? "Reply" : "Send";
        Send.ToolTip = action + " (Enter)";
        AutomationProperties.SetName(Send, action);
        Stop.Visibility = Visible(busy);
        Stop.IsEnabled = !stopping;
        NewChat.IsEnabled = !busy && !_closing;
        StatusLabel.Text = stopping ? "Stopping…" : waiting ? "Waiting for your reply" :
            _connecting ? "Connecting to MCP…" : busy ? "SealBot is thinking…" : "Ready";
        Placeholder.Text = waiting ? "Type your reply…" : busy ? "Request in progress…" : "Message SealBot…";
        UpdateComposer();
        UpdateConversationLayout();
        bool thinking = busy && !_connecting && !waiting && !stopping;
        HeaderSeal.SetThinking(thinking);
        ComposerSeal.SetThinking(thinking);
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
        UpdateHints();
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
        UpdateComposer();
        Files.Children.Clear();
        foreach (string path in _paths)
        {
            var chip = new Button
            {
                Content = new TextBlock { Text = Path.GetFileName(path) + "   ×", TextTrimming = TextTrimming.CharacterEllipsis },
                MaxWidth = MAX_CHIP_WIDTH, ToolTip = "Remove " + path,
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

    private void AddMessage(string author, string message, MessageKind kind = MessageKind.Notice, string question = "")
    {
        _hasMessages = true;
        UpdateConversationLayout();
        bool user = kind == MessageKind.User;
        var block = new StackPanel();
        if (kind is MessageKind.Answer or MessageKind.Error)
        {
            Func<string> copyText = () => message;
            FrameworkElement view = kind == MessageKind.Error
                ? new UnsolvedCard(new Unsolved(_connecting ? "Couldn't connect to MCP" : "Couldn't complete the task",
                    message, null))
                : AnswerView.CreateForChat(message, question, out copyText);
            var header = new DockPanel();
            var copy = CopyButton(copyText);
            DockPanel.SetDock(copy, Dock.Right);
            header.Children.Add(copy);
            header.Children.Add(Label(author, "Accent", true));
            block.Children.Add(header);
            block.Children.Add(view);
        }
        else
        {
            if (!user)
            {
                block.Children.Add(Label(author, "Accent", true));
            }
            block.Children.Add(new TextBox
            {
                Text = message, IsReadOnly = true, IsUndoEnabled = false, TextWrapping = TextWrapping.Wrap,
                BorderThickness = default, Background = Brushes.Transparent, Padding = default, FontSize = 16
            });
        }
        var bubble = new Border
        {
            Child = block, HorizontalAlignment = user ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
            CornerRadius = _messageRadius,
            MaxWidth = user ? MAX_BUBBLE_WIDTH : double.PositiveInfinity, Padding = user ? _messagePadding : default,
            Margin = _messageMargin
        };
        if (user)
        {
            bubble.SetResourceReference(Border.BackgroundProperty, "Tint");
        }
        Transcript.Children.Add(bubble);
        if (SystemParameters.ClientAreaAnimation && IsLoaded)
        {
            bubble.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, _fadeTime));
        }
        TranscriptScroll.ScrollToEnd();
    }

    private static Button CopyButton(Func<string> getText)
    {
        var button = new Button
        {
            Content = COPY_GLYPH, FontFamily = new FontFamily("Segoe MDL2 Assets"),
            Padding = _copyPadding, ToolTip = "Copy answer"
        };
        AutomationProperties.SetName(button, "Copy answer");
        button.SetResourceReference(ForegroundProperty, "Muted");
        button.Click += async (_, _) =>
        {
            try
            {
                Clipboard.SetText(getText());
                button.Content = COPIED_GLYPH;
                await Task.Delay(_copyFeedback);
                button.Content = COPY_GLYPH;
            }
            catch (ExternalException ex)
            {
                MessageBox.Show(ex.Message, "Copy answer", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        return button;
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
        WelcomeSpace.Height = welcome ? _welcomeSpace : new GridLength(0);
        UpdateHints();
    }

    private void UpdateHints()
    {
        bool suggest = Welcome.Visibility == Visibility.Visible && Composer.Text.Length == 0 && _paths.Count == 0;
        Examples.Visibility = Visible(suggest);
        DraftHint.Visibility = Visible(!suggest && Welcome.Visibility == Visibility.Visible);
        Shortcuts.Visibility = Visible(Welcome.Visibility != Visibility.Visible);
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

    /// <summary>Keeps user text, notices and execution failures separate from model-supplied Markdown.</summary>
    private enum MessageKind { User, Answer, Notice, Error }

    private const double MAX_BUBBLE_WIDTH = 570;
    private const double MAX_CHIP_WIDTH = 260;
    private const string COPY_GLYPH = "\uE8C8";
    private const string COPIED_GLYPH = "\uE73E";
    private static readonly Thickness _copyPadding = new(7, 5, 7, 5);
    private static readonly TimeSpan _copyFeedback = TimeSpan.FromSeconds(1.5);
    private static readonly Duration _fadeTime = TimeSpan.FromMilliseconds(160);
    private static readonly GridLength _welcomeSpace = new(0.65, GridUnitType.Star);
    private const string SUN_GLYPH = "\uE706";
    private const string MOON_GLYPH = "\uE708";
    private const string MAXIMIZE_GLYPH = "\uE922";
    private const string RESTORE_GLYPH = "\uE923";
    private static readonly CornerRadius _messageRadius = new(17, 17, 5, 17);
    private static readonly Thickness _messagePadding = new(16, 11, 16, 12);
    private static readonly Thickness _messageMargin = new(0, 4, 0, 20);
    private static readonly Thickness _labelMargin = new(0, 3, 0, 4);
    private static readonly Thickness _logMargin = new(0, 0, 0, 12);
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
