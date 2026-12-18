using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using SealBot.Answers;

namespace SealBot.Performance;

/// <summary>Tracks reachability after repeated chat resets without pinning prior messages.</summary>
internal sealed class SessionAudit
{
    internal SessionAudit(TranscriptViewModel transcript, TranscriptAudit audit, Process process)
    {
        ArgumentNullException.ThrowIfNull(transcript);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(process);
        _transcript = transcript;
        _audit = audit;
        _process = process;
    }

    internal async Task<List<SessionSample>> RunAsync()
    {
        EventManager.RegisterClassHandler(typeof(FlowDocumentScrollViewer), FrameworkElement.LoadedEvent,
            new RoutedEventHandler(ObserveDocument));
        List<SessionSample> samples = [];
        _transcript.TraceMode = true;
        for (int cycle = 1; cycle <= CYCLES; cycle++)
        {
            int priorDocuments = _documents.Count;
            int priorCards = _cards.Count;
            _audit.Append("markdown", cycle);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            _audit.Append("checklist", cycle);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            ObserveEntries();
            await _audit.ResetAsync();
            if (cycle % INTERVAL == 0)
            {
                await TranscriptAudit.SettleAsync();
                if (_cards.Count < cycle || _documents.Count < cycle * ANSWERS_PER_CYCLE)
                {
                    throw new InvalidOperationException("The viewer did not load both fixtures.");
                }
                samples.Add(Capture(cycle, priorDocuments, priorCards));
            }
        }
        return samples;
    }

    private void ObserveEntries()
    {
        foreach (var item in _transcript.Entries)
        {
            _entries.Add(new WeakReference(item));
        }
    }

    private void ObserveDocument(object sender, RoutedEventArgs args)
    {
        if (sender is FlowDocumentScrollViewer viewer && args.OriginalSource == viewer)
        {
            _documents.Add(new WeakReference(viewer.Document));
            if (viewer.Document.Blocks.FirstBlock is BlockUIContainer { Child: ChecklistCard card })
            {
                _cards.Add(new WeakReference(card));
            }
        }
    }

    private SessionSample Capture(int cycle, int priorDocuments, int priorCards)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        double managed = GC.GetTotalMemory(forceFullCollection: true) / MIB;
        _process.Refresh();
        return new SessionSample(cycle, managed, _process.PrivateMemorySize64 / MIB,
            _entries.Count(item => item.IsAlive), _documents.Count(item => item.IsAlive),
            _cards.Count(item => item.IsAlive), _documents.Take(priorDocuments).Count(item => item.IsAlive),
            _cards.Take(priorCards).Count(item => item.IsAlive));
    }

    private const int CYCLES = 50;
    private const int INTERVAL = 10;
    private const int ANSWERS_PER_CYCLE = 2;
    private const double MIB = 1024 * 1024;
    private readonly List<WeakReference> _entries = [];
    private readonly List<WeakReference> _documents = [];
    private readonly List<WeakReference> _cards = [];
    private readonly TranscriptViewModel _transcript;
    private readonly TranscriptAudit _audit;
    private readonly Process _process;
}
