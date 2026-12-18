using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using SealBot.Answers;

namespace SealBot;

/// <summary>Renders a transcript entry with its accessible copy action.</summary>
internal sealed class MessageBubble : ContentControl
{
    /// <summary>Renders the bound message when its template receives a new transcript entry.</summary>
    public MessageBubble()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Focusable = false;
        DataContextChanged += (_, args) =>
        {
            BeginAnimation(OpacityProperty, null);
            if (args.NewValue is not ChatMessage item)
            {
                Content = null;
                return;
            }

            var state = MessageViewState.For(item);
            Content = Create(item, state);
            if (!state.Presented && SystemParameters.ClientAreaAnimation)
            {
                BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, _fadeTime));
            }
            state.Presented = true;
        };
    }

    private static Border Create(ChatMessage item, MessageViewState state)
    {
        var (author, message, kind, question, connecting) = item;
        bool user = kind == MessageKind.User;
        var block = new StackPanel();
        if (kind is MessageKind.Answer or MessageKind.Error)
        {
            Func<string> copyText = () => message;
            FrameworkElement view = kind == MessageKind.Error
                ? new UnsolvedCard(new Unsolved(connecting ? "Couldn't connect to MCP" : "Couldn't complete the task",
                    message, null))
                : AnswerView.CreateForChat(message, question, out copyText, state);
            var header = new DockPanel();
            var copy = CopyButton(copyText);
            DockPanel.SetDock(copy, Dock.Right);
            header.Children.Add(copy);
            if (item.Position is not null)
            {
                var actions = new ContentPresenter { Content = item };
                actions.SetResourceReference(ContentPresenter.ContentTemplateProperty, ACTIONS_TEMPLATE);
                DockPanel.SetDock(actions, Dock.Right);
                header.Children.Add(actions);
            }
            header.Children.Add(Label(author, "Accent", true));
            block.Children.Add(header);
            block.Children.Add(view);
            if (item.Retrieval is { } report)
            {
                block.Children.Add(Label(report.Usage, "Muted", true));
                if (report.NeedsReview)
                {
                    block.Children.Add(Label("Check the highlighted citations against the excerpts.", "Accent", true));
                }
                block.Children.Add(Label(report.Summary, report.NeedsReview ? "Accent" : "Muted"));
                if (!report.Steps.IsEmpty)
                {
                    block.Children.Add(new Expander
                    {
                        Header = Label("Library activity", "Accent"),
                        Content = Label(string.Join(Environment.NewLine, report.Steps), "Ink")
                    });
                }
            }
            if (!item.References.IsEmpty)
            {
                block.Children.Add(Label("Retrieved library passages", "Muted", true));
                for (int i = 0; i < item.References.Length; i++)
                {
                    var passage = item.References[i];
                    string label = item.Retrieval?.Labels[i] ?? $"{passage.Document} · {passage.Location}";
                    var text = new TextBox
                    {
                        Text = passage.Text,
                        IsReadOnly = true,
                        TextWrapping = TextWrapping.Wrap,
                        BorderThickness = default,
                        Background = Brushes.Transparent
                    };
                    text.SetResourceReference(ForegroundProperty, "Ink");
                    block.Children.Add(new Expander
                    {
                        Header = Label(label, "Accent"),
                        Content = text
                    });
                }
            }
        }
        else
        {
            if (!user)
            {
                block.Children.Add(Label(author, "Accent", true));
            }
            var text = new TextBox
            {
                Text = message,
                IsReadOnly = true,
                IsUndoEnabled = false,
                TextWrapping = TextWrapping.Wrap,
                BorderThickness = default,
                Background = Brushes.Transparent,
                Padding = default,
                FontSize = MESSAGE_FONT_SIZE
            };
            state.Restore(text);
            block.Children.Add(text);
        }
        var bubble = new Border
        {
            Child = block,
            HorizontalAlignment = user ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
            CornerRadius = _messageRadius,
            MaxWidth = user ? MAX_BUBBLE_WIDTH : double.PositiveInfinity,
            Padding = user ? _messagePadding : default,
            Margin = _messageMargin
        };
        if (user)
        {
            bubble.SetResourceReference(Border.BackgroundProperty, "Tint");
        }
        return bubble;
    }

    private static Button CopyButton(Func<string> getText)
    {
        var button = new Button
        {
            Content = COPY_GLYPH,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            Padding = _copyPadding,
            ToolTip = "Copy answer"
        };
        AutomationProperties.SetName(button, "Copy answer");
        button.SetResourceReference(Control.ForegroundProperty, "Muted");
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

    internal static TextBlock Label(string text, string color, bool bold = false)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = LABEL_FONT_SIZE,
            TextWrapping = TextWrapping.Wrap,
            Margin = _labelMargin,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, color);
        return label;
    }

    private static readonly Duration _fadeTime = TimeSpan.FromMilliseconds(160);
    private const string ACTIONS_TEMPLATE = "SavedAnswerActions";
    private const double MESSAGE_FONT_SIZE = 16;
    private const double LABEL_FONT_SIZE = 13;
    private const double MAX_BUBBLE_WIDTH = 570;
    private const string COPY_GLYPH = "\uE8C8";
    private const string COPIED_GLYPH = "\uE73E";
    private static readonly Thickness _copyPadding = new(7, 5, 7, 5);
    private static readonly TimeSpan _copyFeedback = TimeSpan.FromSeconds(1.5);
    private static readonly CornerRadius _messageRadius = new(17, 17, 5, 17);
    private static readonly Thickness _messagePadding = new(16, 11, 16, 12);
    private static readonly Thickness _messageMargin = new(0, 4, 0, 20);
    private static readonly Thickness _labelMargin = new(0, 3, 0, 4);
}
