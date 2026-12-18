using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using SealBot.Answers;

namespace SealBot.Performance;

/// <summary>Measures the same route through mixed answers at three history sizes.</summary>
internal sealed class ScrollAudit
{
    internal ScrollAudit(TranscriptView list, TranscriptAudit audit, Process process)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(process);
        _list = list;
        _audit = audit;
        _process = process;
    }

    internal async Task<List<ScrollSample>> RunAsync()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var scroll = (ScrollViewer)VisualTreeHelper.GetChild(_list, 0);
        // The probe owns one window and exits after this scenario.
        EventManager.RegisterClassHandler(typeof(FlowDocumentScrollViewer), FrameworkElement.LoadedEvent,
            new RoutedEventHandler(CountDocument));
        List<ScrollSample> rows = [];
        foreach (int turns in _sizes)
        {
            for (int turn = 0; turn < turns; turn++)
            {
                _audit.Append(_fixtures[turn % _fixtures.Length], turn);
            }
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await TranscriptAudit.TimeAsync(scroll.ScrollToTop);
            double step = scroll.ViewportHeight;
            if (step <= 0 || scroll.ScrollableHeight < PAGES * step || scroll.VerticalOffset != 0)
            {
                throw new InvalidOperationException("The scroll route must start at the top and fit in the history.");
            }
            rows.Add(Capture("start", turns, [], 0));
            rows.Add(await TraverseAsync(scroll, turns, step, "down", forward: true));
            rows.Add(await TraverseAsync(scroll, turns, step, "back", forward: false));
            rows.Add(await TraverseAsync(scroll, turns, step, "revisit", forward: true));
            await TranscriptAudit.TimeAsync(scroll.ScrollToEnd);
            if (_list.ItemContainerGenerator.ContainerFromIndex(_list.Items.Count - 1) is null ||
                scroll.ScrollableHeight - scroll.VerticalOffset > OFFSET_TOLERANCE)
            {
                throw new InvalidOperationException("The transcript did not return to the last answer.");
            }
            await _audit.ResetAsync();
            await TranscriptAudit.SettleAsync();
            rows.Add(Capture("reset", turns, [], 0));
        }
        return rows;
    }

    private async Task<ScrollSample> TraverseAsync(ScrollViewer scroll, int turns, double step, string phase,
        bool forward)
    {
        List<double> samples = [];
        long allocated = 0;
        for (int i = 1; i <= PAGES; i++)
        {
            double target = (forward ? i : PAGES - i) * step;
            long before = GC.GetAllocatedBytesForCurrentThread();
            samples.Add(await TranscriptAudit.TimeAsync(() => scroll.ScrollToVerticalOffset(target)));
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            if (Math.Abs(scroll.VerticalOffset - target) > OFFSET_TOLERANCE)
            {
                throw new InvalidOperationException($"Missed scroll offset {target} at {scroll.VerticalOffset}.");
            }
        }
        return Capture(phase, turns, samples, allocated);
    }

    private void CountDocument(object sender, RoutedEventArgs args)
    {
        var viewer = (FlowDocumentScrollViewer)sender;
        if (args.OriginalSource == viewer && _seen.TryAdd(viewer.Document, this))
        {
            _documents++;
            if (viewer.Document.Blocks.FirstBlock is BlockUIContainer { Child: ChecklistCard })
            {
                _checklists++;
            }
        }
    }

    private ScrollSample Capture(string phase, int turns, List<double> samples, long allocated)
    {
        int realized = Enumerable.Range(0, _list.Items.Count)
            .Count(index => _list.ItemContainerGenerator.ContainerFromIndex(index) is not null);
        if (samples.Count > 0 && (realized == 0 || realized == _list.Items.Count))
        {
            throw new InvalidOperationException("The transcript must show a virtualized slice of the history.");
        }
        var result = new ScrollSample(Measurement.Capture(_process, phase, samples, turns, realized),
            _documents, _checklists, allocated, samples.Sum());
        _documents = 0;
        _checklists = 0;
        return result;
    }

    private const int PAGES = 12;
    private const double OFFSET_TOLERANCE = 1;
    private static readonly int[] _sizes = [100, 500, 1000];
    private static readonly string[] _fixtures = ["plain", "checklist", "markdown"];
    private readonly ConditionalWeakTable<FlowDocument, ScrollAudit> _seen = new();
    private int _documents;
    private int _checklists;
    private readonly TranscriptView _list;
    private readonly TranscriptAudit _audit;
    private readonly Process _process;
}
