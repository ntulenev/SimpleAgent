using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using SimpleAgent.Models.Runs;
using Md = Markdig.Extensions.Tables;
using Block = System.Windows.Documents.Block;
using Inline = System.Windows.Documents.Inline;

namespace SealBot.Answers;

/// <summary>Renders assistant Markdown as a selectable document using only native, known WPF elements.</summary>
internal static class AnswerView
{
    internal static RichTextBox Create(string answer) => Create(answer, out _);

    internal static RichTextBox Create(string answer, out Func<string> copyText) =>
        Render(answer, DesktopTopic.Default, out copyText, out _);

    /// <summary>Keeps the original Markdown when the model gives prose instead of a structured card.</summary>
    /// <param name="answer">The model's complete answer.</param>
    /// <param name="question">The message that prompted the answer.</param>
    /// <param name="copyText">Returns plain widget values and preserves surrounding Markdown.</param>
    internal static FrameworkElement CreateForChat(string answer, string question, out Func<string> copyText)
    {
        var topic = DesktopTopics.Detect(question);
        var view = Render(answer, topic, out copyText, out bool decorate);
        return decorate ? new TopicCard(topic, view) : view;
    }

    private static RichTextBox Render(string answer, DesktopTopic topic, out Func<string> copyText, out bool decorate)
    {
        var document = new FlowDocument { PagePadding = default };
        copyText = () => answer;
        decorate = false;
        try
        {
            var markdown = Markdown.Parse(answer, _pipeline);
            AppendBlocks(document.Blocks, markdown, topic);
            var widgets = markdown.Zip(document.Blocks)
                .Where(pair => pair.Second is BlockUIContainer)
                .Select(pair => (pair.First.Span, ((BlockUIContainer)pair.Second).Child))
                .Reverse().ToArray();
            if (widgets.Length != 0)
            {
                copyText = () => CopyText(answer, widgets);
            }
            if (document.Blocks.Count == 0)
            {
                document.Blocks.Add(new Paragraph(new Run(answer)));
            }
            decorate = topic != DesktopTopic.Default && widgets.Length == 0 && markdown.Count > 0
                && !markdown.Any(block => block is CodeBlock or Md.Table);
            if (topic == DesktopTopic.Sports && widgets is [(_, TimelineCard timeline)])
            {
                timeline.ShowAthlete();
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            // An unsupported layout must not discard the answer or turn a completed run into a failure.
            document = new FlowDocument(new Paragraph(new Run(answer))) { PagePadding = default };
        }

        var view = new RichTextBox(document)
        {
            IsReadOnly = true, IsDocumentEnabled = true, IsUndoEnabled = false,
            BorderThickness = default, Padding = default, Background = Brushes.Transparent, FontSize = BODY_SIZE,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        view.SetResourceReference(Control.ForegroundProperty, "Ink");
        view.SetResourceReference(RichTextBox.SelectionBrushProperty, "Accent");
        return view;
    }

    private static string CopyText(string original, (SourceSpan Span, UIElement Widget)[] widgets)
    {
        // Keep links, source code and table syntax intact. Only replace rendered data blocks.
        var text = new StringBuilder(original);
        foreach (var (span, widget) in widgets)
        {
            text.Remove(span.Start, span.Length);
            text.Insert(span.Start, AutomationProperties.GetName(widget));
        }
        return text.ToString();
    }

    private static void AppendBlocks(BlockCollection blocks, ContainerBlock container,
        DesktopTopic topic = DesktopTopic.Default)
    {
        foreach (var source in container)
        {
            Block block = source switch
            {
                CodeBlock code => Code(code, topic),
                ListBlock list => List(list),
                Md.Table table => Table(table),
                QuoteBlock quote => Quote(quote),
                ThematicBreakBlock => new Paragraph { BorderThickness = _underline, BorderBrush = Brushes.Gray },
                LeafBlock leaf => Paragraph(leaf),
                _ => new Paragraph(new Run(source.ToString()))
            };
            block.Margin = _spacing;
            blocks.Add(block);
        }
    }

    private static Paragraph Paragraph(LeafBlock leaf)
    {
        var paragraph = new Paragraph();
        if (leaf is HeadingBlock heading)
        {
            paragraph.FontSize = heading.Level switch { 1 => 24, 2 => 20, _ => 18 };
            paragraph.FontWeight = FontWeights.SemiBold;
        }
        if (leaf.Inline is { } content)
        {
            AppendInlines(paragraph.Inlines, content);
        }
        return paragraph;
    }

    private static Block Code(CodeBlock code, DesktopTopic topic)
    {
        string content = code.Lines.ToString();
        if (code is FencedCodeBlock { Parent: MarkdownDocument, ClosingFencedCharCount: > 0 } fence &&
            AnswerWidget.Parse(fence.Info, content, topic) is { } widget)
        {
            return new BlockUIContainer(widget);
        }

        var text = new Paragraph(new Run(content))
        {
            FontFamily = _mono, FontSize = CODE_SIZE, Padding = _codePadding
        };
        text.SetResourceReference(TextElement.BackgroundProperty, "Hover");
        return text;
    }

    private static List List(ListBlock list)
    {
        var result = new List
        {
            MarkerStyle = list.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            Padding = _listPadding
        };
        if (list.IsOrdered && int.TryParse(list.OrderedStart, out int start) && start > 0)
        {
            result.StartIndex = start;
        }
        foreach (var item in list.OfType<ListItemBlock>())
        {
            var entry = new ListItem();
            AppendBlocks(entry.Blocks, item);
            result.ListItems.Add(entry);
        }
        return result;
    }

    private static Section Quote(QuoteBlock quote)
    {
        var section = new Section { BorderThickness = _quoteLine, Padding = _quotePadding };
        section.SetResourceReference(Block.BorderBrushProperty, "Accent");
        AppendBlocks(section.Blocks, quote);
        return section;
    }

    private static Table Table(Md.Table source)
    {
        var result = new Table { CellSpacing = 0, FontSize = TABLE_SIZE };
        var body = new TableRowGroup();
        result.RowGroups.Add(body);
        foreach (var row in source.OfType<Md.TableRow>())
        {
            var output = new TableRow();
            if (row.IsHeader)
            {
                output.FontWeight = FontWeights.SemiBold;
                output.SetResourceReference(TextElement.BackgroundProperty, "Hover");
            }
            foreach (var cell in row.OfType<Md.TableCell>())
            {
                var value = new TableCell { Padding = _cellPadding, BorderThickness = _underline };
                value.SetResourceReference(TableCell.BorderBrushProperty, "Line");
                AppendBlocks(value.Blocks, cell);
                output.Cells.Add(value);
            }
            body.Rows.Add(output);
        }
        return result;
    }

    private static void AppendInlines(InlineCollection target, ContainerInline content)
    {
        foreach (var part in content)
        {
            Inline output = part switch
            {
                LiteralInline literal => new Run(literal.Content.ToString()),
                LineBreakInline => new LineBreak(),
                CodeInline code => InlineCode(code.Content),
                HtmlEntityInline entity => new Run(entity.Transcoded.ToString()),
                EmphasisInline emphasis => Emphasis(emphasis),
                LinkInline link => Link(link.Url, link),
                AutolinkInline auto => Link(auto.Url, null),
                _ => new Run(part.ToString())
            };
            target.Add(output);
        }
    }

    private static Span Emphasis(EmphasisInline emphasis)
    {
        Span span = emphasis.DelimiterCount == 1 ? new Italic() : new Bold();
        AppendInlines(span.Inlines, emphasis);
        return span;
    }

    private static Run InlineCode(string content)
    {
        var run = new Run(content) { FontFamily = _mono, FontSize = CODE_SIZE };
        run.SetResourceReference(TextElement.BackgroundProperty, "Hover");
        return run;
    }

    private static Inline Link(string? url, LinkInline? label)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps ||
            address.UserInfo.Length != 0 || label?.IsImage == true)
        {
            var plain = new Span();
            if (label is not null)
            {
                AppendInlines(plain.Inlines, label);
            }
            plain.Inlines.Add(new Run($" ({url})"));
            return plain;
        }

        var link = new Hyperlink { ToolTip = address.AbsoluteUri };
        link.SetResourceReference(TextElement.ForegroundProperty, "Accent");
        if (label?.FirstChild is not null)
        {
            AppendInlines(link.Inlines, label);
        }
        else
        {
            link.Inlines.Add(new Run(address.AbsoluteUri));
        }
        link.Click += (_, _) => OpenSource(address);
        return link;
    }

    private static void OpenSource(Uri address)
    {
        try
        {
            Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Win32Exception ex)
        {
            MessageBox.Show(ex.Message, "Open source", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private const double BODY_SIZE = 16;
    private const double CODE_SIZE = 14;
    private const double TABLE_SIZE = 15;
    private static readonly FontFamily _mono = new("Cascadia Mono, Consolas");
    private static readonly Thickness _spacing = new(0, 3, 0, 6);
    private static readonly Thickness _underline = new(0, 0, 0, 1);
    private static readonly Thickness _codePadding = new(12);
    private static readonly Thickness _listPadding = new(24, 0, 0, 0);
    private static readonly Thickness _quoteLine = new(3, 0, 0, 0);
    private static readonly Thickness _quotePadding = new(12, 0, 0, 0);
    private static readonly Thickness _cellPadding = new(8, 4, 8, 4);
    private static readonly MarkdownPipeline _pipeline = new MarkdownPipelineBuilder()
        .DisableHtml().UsePipeTables().UseAutoLinks().Build();
}
