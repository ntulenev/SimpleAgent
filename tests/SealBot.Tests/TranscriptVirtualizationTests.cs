using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SealBot.Answers;
using Xunit;

namespace SealBot.Tests;

public sealed class TranscriptVirtualizationTests
{
    [Fact]
    public Task TraceAppendsOncePerBurstAndIgnoresQueuedUpdatesAfterResetAsync() =>
        WithTranscriptAsync((transcript, window, _) =>
        {
            transcript.TraceMode = true;
            transcript.Detail("Tool", null, "First");
            Drain(window);
            var view = Find<TraceBox>(window);
            int edits = 0;
            view.TextChanged += (_, _) => edits++;
            view.Select(view.Text.IndexOf("First", StringComparison.Ordinal), 5);
            for (int i = 0; i < 100; i++)
            {
                transcript.Detail("Tool", null, $"Result {i}");
            }
            Drain(window);
            Assert.Equal(1, edits);
            Assert.Equal("First", view.SelectedText);
            Assert.Equal(Assert.IsType<RunLogViewModel>(Assert.Single(transcript.Entries)).Trace, view.Text);
            transcript.ActivityMode = true;
            Drain(window);
            transcript.Detail("Tool", null, "Hidden");
            transcript.TraceMode = true;
            Drain(window);
            Assert.Contains("Hidden", Find<TraceBox>(window).Text);
            transcript.Detail("Tool", null, "Stale");
            transcript.Clear();
            transcript.Detail("Tool", null, "Fresh");
            Drain(window);
            Assert.DoesNotContain("Stale", Find<TraceBox>(window).Text);
            Assert.Contains("Fresh", Find<TraceBox>(window).Text);
        });

    [Fact]
    public Task DocumentUsesTheCurrentThemeAndKeepsFormattedTextWhenResizedAsync() =>
        WithTranscriptAsync((transcript, window, _) =>
        {
            window.FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");
            window.Resources["Ink"] = Brushes.Black;
            window.Resources["Accent"] = Brushes.Blue;
            transcript.Message("SealBot", "## Title\n\nSome **bold** text and [source](https://example.org)",
                MessageKind.Answer);
            Drain(window);
            var view = Entry<FlowDocumentScrollViewer>((TranscriptView)window.Content, 0);
            var paragraph = Assert.IsType<Paragraph>(view.Document.Blocks.LastBlock);
            var link = Assert.IsType<Hyperlink>(paragraph.Inlines.LastInline);
            Assert.Equal(Brushes.Black, paragraph.Foreground);
            Assert.Equal(Brushes.Blue, link.Foreground);
            Assert.Equal(16, paragraph.FontSize);
            Assert.Equal(window.FontFamily, paragraph.FontFamily);
            view.Selection.Select(paragraph.ContentStart, paragraph.ContentEnd);
            window.Resources["Ink"] = Brushes.White;
            window.Resources["Accent"] = Brushes.Cyan;
            window.Width = 680;
            Drain(window);
            Assert.Equal(Brushes.White, paragraph.Foreground);
            Assert.Equal(Brushes.Cyan, link.Foreground);
            Assert.Equal(Brushes.Cyan, view.SelectionBrush);
            Assert.Equal("Some bold text and source", view.Selection.Text);
        });

    [Fact]
    public Task TallAnswersUseTheTranscriptForScrollingAndKeepNativeSelectionAsync() =>
        WithTranscriptAsync((transcript, window, scroll) =>
        {
            var list = (TranscriptView)window.Content;
            string body = string.Join("\n\n", Enumerable.Range(1, 40).Select(i => $"**Section {i}**. Text"));
            transcript.Message("SealBot", body + "\n\n[Source](https://example.org)", MessageKind.Answer);
            Drain(window);
            AssertAtEnd(scroll);
            var view = Entry<FlowDocumentScrollViewer>(list, 0);
            var inner = Find<ScrollViewer>(view);
            Assert.True(view.ActualHeight > scroll.ViewportHeight);
            var end = view.Document.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            Assert.InRange(end.Bottom, view.ActualHeight - 20, view.ActualHeight + 1);
            Assert.Equal(0, inner.ScrollableHeight);
            Assert.Equal(0, inner.ScrollableWidth);
            var first = Assert.IsType<Paragraph>(view.Document.Blocks.FirstBlock);
            var last = Assert.IsType<Paragraph>(view.Document.Blocks.LastBlock);
            var link = Assert.IsType<Hyperlink>(last.Inlines.FirstInline);
            Assert.True(link.IsEnabled);
            view.Selection.Select(first.ContentStart, last.ContentEnd);
            Assert.StartsWith("Section 1. Text", view.Selection.Text);
            Assert.EndsWith("Source", view.Selection.Text.TrimEnd());
            Assert.True(ApplicationCommands.Copy.CanExecute(null, view));

            double bottom = scroll.VerticalOffset;
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, 120)
            {
                RoutedEvent = Mouse.PreviewMouseWheelEvent
            };
            inner.RaiseEvent(wheel);
            if (!wheel.Handled)
            {
                wheel.RoutedEvent = Mouse.MouseWheelEvent;
                inner.RaiseEvent(wheel);
            }
            Drain(window);
            Assert.True(scroll.VerticalOffset < bottom);
            Assert.StartsWith("Section 1. Text", view.Selection.Text);
        });

    [Fact]
    public Task EmbeddedChecklistRemainsInteractiveInTheDocumentViewerAsync() =>
        WithTranscriptAsync((transcript, window, _) =>
        {
            var list = (TranscriptView)window.Content;
            transcript.Message("SealBot", CHECKLIST, MessageKind.Answer);
            Drain(window);
            var view = Entry<FlowDocumentScrollViewer>(list, 0);
            var box = Find<CheckBox>(view);
            Assert.True(box.IsEnabled);
            box.IsChecked = true;
            Drain(window);
            Assert.True(Tasks(list, 0)[0].Items[0].Completed);
            Assert.Equal(0, Tasks(list, 0)[1].Completed);
        });

    [Fact]
    public Task FollowingAnAppendSkipsTheOldScrollPositionAsync() => WithTranscriptAsync((transcript, window, scroll) =>
    {
        for (int i = 0; i < 30; i++)
        {
            transcript.Message("You", $"Line {i}", MessageKind.User);
        }
        Drain(window);
        AssertAtEnd(scroll);
        double previous = scroll.VerticalOffset;
        var gaps = new List<double>();
        scroll.ScrollChanged += (_, args) =>
        {
            if (args.OriginalSource == scroll && args.ExtentHeightChange > 0)
            {
                gaps.Add(scroll.ScrollableHeight - scroll.VerticalOffset);
            }
        };

        transcript.Message("You", "Another line", MessageKind.User);
        Drain(window);
        Assert.True(scroll.VerticalOffset > previous);
        Assert.NotEmpty(gaps);
        Assert.All(gaps, distance => Assert.InRange(distance, -1, 1));
    });

    [Fact]
    public Task FollowHandlesGrowingDetailsAndRespectsReadingPositionAsync() =>
        WithTranscriptAsync((transcript, window, scroll) =>
        {
            for (int i = 0; i < 30; i++)
            {
                transcript.Message("You", $"Question {i}", MessageKind.User);
            }
            Drain(window);
            transcript.Detail("Model", "Reading", "Started");
            Drain(window);
            double previous = scroll.VerticalOffset;
            transcript.Detail("Model", "Finished", "Done");
            Drain(window);
            AssertAtEnd(scroll);
            Assert.True(scroll.VerticalOffset > previous);

            scroll.ScrollToTop();
            Drain(window);
            transcript.Detail("Tool", "Writing", "Result");
            transcript.Message("SealBot", "Done", MessageKind.Answer);
            Drain(window);
            Assert.Equal(0, scroll.VerticalOffset);
        });

    [Fact]
    public Task EndFollowsNewTurnsButReadingHistoryDoesNotJumpAsync() =>
        WithTranscriptAsync((transcript, window, scroll) =>
    {
        var list = (TranscriptView)window.Content;
        for (int turn = 0; turn < 60; turn++)
        {
            transcript.Message("You", $"Question {turn}", MessageKind.User);
            transcript.Detail("Model", "Reading", "Preparing a reply");
            transcript.Message("SealBot", $"**Answer {turn}**", MessageKind.Answer);
        }
        Drain(window);
        AssertAtEnd(scroll);
        Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(0));
        Assert.NotNull(list.ItemContainerGenerator.ContainerFromIndex(list.Items.Count - 1));
        Assert.True(Find<VirtualizingStackPanel>(list).Children.Count < list.Items.Count / 2);

        scroll.ScrollToTop();
        Drain(window);
        Assert.Equal(0, scroll.VerticalOffset);
        Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(list.Items.Count - 1));
        scroll.ScrollToVerticalOffset(137);
        Drain(window);
        double reading = scroll.VerticalOffset;
        Assert.InRange(reading, 136, 138);
        transcript.Message("SealBot", "Later reply", MessageKind.Answer);
        Drain(window);
        Assert.Equal(reading, scroll.VerticalOffset, 1);
        Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(list.Items.Count - 1));

        scroll.ScrollToEnd();
        Drain(window);
        AssertAtEnd(scroll);
        transcript.Message("SealBot", string.Join("\n\n", Enumerable.Repeat("Long text", 100)), MessageKind.Answer);
        Drain(window);
        AssertAtEnd(scroll);
        window.Width = 720;
        transcript.TraceMode = true;
        Drain(window);
        AssertAtEnd(scroll);
        scroll.ScrollToTop();
        Drain(window);
        transcript.Clear();
        Drain(window);
        Assert.Empty(list.Items);
        Assert.Equal(0, scroll.VerticalOffset);
        transcript.Message("You", new string('A', 5000), MessageKind.User);
        Drain(window);
        AssertAtEnd(scroll);
    });

    [Fact]
    public Task NearScrollReusesAnswersButLongJumpsAndResetReleaseContainersAsync() =>
        WithTranscriptAsync((transcript, window, scroll) =>
        {
            var list = (TranscriptView)window.Content;
            transcript.Message("SealBot", CHECKLIST, MessageKind.Answer);
            for (int i = 1; i < 180; i++)
            {
                transcript.Message("SealBot", $"**Answer {i}**", MessageKind.Answer);
            }
            Drain(window);
            var following = VirtualizingPanel.GetCacheLength(list);
            Assert.True(following.CacheBeforeViewport > 0);
            scroll.ScrollToTop();
            Drain(window);
            Assert.Equal(0, VirtualizingPanel.GetCacheLength(list).CacheAfterViewport);
            var view = Entry<FlowDocumentScrollViewer>(list, 0);
            var box = Find<CheckBox>(view);
            box.IsChecked = true;
            scroll.ScrollToVerticalOffset(view.ActualHeight + scroll.ViewportHeight);
            Drain(window);
            Assert.True(scroll.VerticalOffset > view.ActualHeight);
            scroll.ScrollToTop();
            Drain(window);
            Assert.Same(view, Entry<FlowDocumentScrollViewer>(list, 0));
            Assert.True(Find<CheckBox>(view).IsChecked);

            scroll.ScrollToEnd();
            Drain(window);
            AssertAtEnd(scroll);
            Assert.Equal(following, VirtualizingPanel.GetCacheLength(list));
            Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(0));
            scroll.ScrollToTop();
            Drain(window);
            var restored = Entry<FlowDocumentScrollViewer>(list, 0);
            Assert.NotSame(view, restored);
            Assert.True(Find<CheckBox>(restored).IsChecked);
            transcript.Clear();
            Drain(window);
            Assert.Empty(list.Items);
            Assert.Equal(following, VirtualizingPanel.GetCacheLength(list));
            transcript.Message("SealBot", CHECKLIST, MessageKind.Answer);
            Drain(window);
            Assert.False(Find<CheckBox>(Entry<FlowDocumentScrollViewer>(list, 0)).IsChecked);
        });

    [Fact]
    public Task ScrollingManyPagesDoesNotAccumulateOffscreenRowsAsync() =>
        WithTranscriptAsync((transcript, window, scroll) =>
    {
        var list = (TranscriptView)window.Content;
        for (int i = 0; i < 250; i++)
        {
            transcript.Message("You", $"Question {i}", MessageKind.User);
        }
        Drain(window);
        scroll.ScrollToTop();
        Drain(window);

        for (int page = 1; page <= 16; page++)
        {
            scroll.ScrollToVerticalOffset(page * scroll.ViewportHeight);
            Drain(window);
            var realized = Enumerable.Range(0, list.Items.Count)
                .Select(list.ItemContainerGenerator.ContainerFromIndex).OfType<FrameworkElement>().ToArray();
            Assert.NotEmpty(realized);
            int distant = realized.Count(item =>
            {
                double top = item.TranslatePoint(default, scroll).Y;
                return top >= scroll.ActualHeight + scroll.ViewportHeight ||
                    top + item.ActualHeight <= -scroll.ViewportHeight;
            });
            Assert.InRange(distant, 0, 12);
        }
        Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(0));
    });

    [Fact]
    public Task RecreatedMessagesRestoreSelectionsAndIndependentChecklistsAsync() =>
        WithTranscriptAsync((transcript, window, scroll) =>
        {
            var list = (TranscriptView)window.Content;
            transcript.Message("You", "Review tasks", MessageKind.User);
            transcript.Message("SealBot", "**Plan** and details", MessageKind.Answer);
            transcript.Message("SealBot", CHECKLIST, MessageKind.Answer);
            Drain(window);
            var question = Entry<TextBox>(list, 0);
            question.Select(0, 6);
            var answer = Entry<FlowDocumentScrollViewer>(list, 1);
            var paragraph = Assert.IsType<Paragraph>(answer.Document.Blocks.FirstBlock);
            var title = Assert.IsType<Bold>(paragraph.Inlines.FirstInline);
            answer.Selection.Select(title.ContentStart, title.ContentEnd);
            Assert.Equal("Plan", answer.Selection.Text);
            var tasks = Tasks(list, 2);
            tasks[0].Items[0].Completed = true;
            tasks[1].Items[1].Completed = true;

            for (int turn = 0; turn < 80; turn++)
            {
                transcript.Message("You", $"Other {turn}", MessageKind.User);
            }
            transcript.Message("SealBot", CHECKLIST, MessageKind.Answer);
            Drain(window);
            Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(2));
            Assert.All(Tasks(list, list.Items.Count - 1), item => Assert.Equal(0, item.Completed));
            scroll.ScrollToTop();
            Drain(window);
            Assert.Equal(0, scroll.VerticalOffset);
            Assert.NotSame(question, Entry<TextBox>(list, 0));
            Assert.NotSame(answer, Entry<FlowDocumentScrollViewer>(list, 1));
            Assert.Equal("Review", Entry<TextBox>(list, 0).SelectedText);
            Assert.Equal("Plan", Entry<FlowDocumentScrollViewer>(list, 1).Selection.Text);
            var restored = Tasks(list, 2);
            Assert.True(restored[0].Items[0].Completed);
            Assert.False(restored[0].Items[1].Completed);
            Assert.True(restored[1].Items[1].Completed);
            Assert.False(restored[1].Items[0].Completed);
        });

    private static ChecklistViewModel[] Tasks(ItemsControl list, int index) =>
        Entry<FlowDocumentScrollViewer>(list, index).Document.Blocks.OfType<BlockUIContainer>()
            .Select(block => Assert.IsType<ChecklistViewModel>(Assert.IsType<ChecklistCard>(block.Child).DataContext))
            .ToArray();

    private static T Entry<T>(ItemsControl list, int index) where T : DependencyObject
    {
        var row = list.ItemContainerGenerator.ContainerFromIndex(index);
        Assert.NotNull(row);
        return Find<T>(row);
    }

    private static T Find<T>(DependencyObject root) where T : DependencyObject =>
        Descendants(root).OfType<T>().First();

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var nested in Descendants(child))
            {
                yield return nested;
            }
        }
    }

    private static void AssertAtEnd(ScrollViewer scroll)
    {
        Assert.True(scroll.ScrollableHeight > 0);
        Assert.InRange(scroll.ScrollableHeight - scroll.VerticalOffset, -1, 1);
    }

    private static void Drain(Window window) =>
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static Task WithTranscriptAsync(Action<TranscriptViewModel, Window, ScrollViewer> check) =>
        AnswerViewTests.OnDesktopAsync(() =>
        {
            var transcript = new TranscriptViewModel();
            var list = new TranscriptView { ItemsSource = transcript.Entries };
            var window = new Window
            {
                Content = list,
                Width = 1000,
                Height = 520,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual
            };
            window.Left = SystemParameters.VirtualScreenLeft - window.Width - 1;
            try
            {
                window.Show();
                Drain(window);
                check(transcript, window, Find<ScrollViewer>(list));
            }
            finally
            {
                window.Close();
                Drain(window);
            }
        });

    private const string CHECKLIST = """
        ```checklist
        {"title":"Plan","items":["A","B"]}
        ```

        ```checklist
        {"title":"Plan","items":["A","B"]}
        ```
        """;
}
