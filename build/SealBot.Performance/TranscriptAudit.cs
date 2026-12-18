using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using SealBot.Answers;

namespace SealBot.Performance;

/// <summary>Measures synthetic turns, display changes and reset in the live transcript.</summary>
internal sealed class TranscriptAudit
{
    internal TranscriptAudit(MainWindow window, ConversationViewModel model, Process process)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(process);
        _window = window;
        _model = model;
        _process = process;
    }

    internal async Task<IReadOnlyList<Measurement>> MeasureAsync(string scenario, double startupMs)
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Record("startup", 0, [startupMs]);
        double first = await TimeAsync(() => Append(scenario, 0));
        CheckAnswer(scenario);
        Record("first", 1, [first]);
        await ResetAsync();
        await SettleAsync();
        Record("warm", 0, []);

        List<double> samples = [];
        for (int turn = 1; turn <= TOTAL_TURNS; turn++)
        {
            samples.Add(await TimeAsync(() => Append(scenario, turn)));
            if (turn == EARLY_TURNS || turn == MID_TURNS || turn == TOTAL_TURNS)
            {
                Record("append", turn, samples);
                samples.Clear();
            }
        }

        Record("trace", TOTAL_TURNS, [await TimeAsync(() => _model.Transcript.TraceMode = true)]);
        Record("answer", TOTAL_TURNS, [await TimeAsync(() => _model.Transcript.AnswerMode = true)]);
        Record("activity", TOTAL_TURNS, [await TimeAsync(() => _model.Transcript.ActivityMode = true)]);
        Record("resize", TOTAL_TURNS, [await TimeAsync(() => _window.Width = NARROW_WIDTH)]);
        var started = Stopwatch.GetTimestamp();
        await ResetAsync();
        Record("reset", 0, [Stopwatch.GetElapsedTime(started).TotalMilliseconds]);
        await SettleAsync();
        Record("settled", 0, []);
        return [.. _rows];
    }

    private void CheckAnswer(string scenario)
    {
        var answer = FindAnswer(_window.TranscriptList);
        if (answer is null || answer.ActualHeight <= 0 ||
            scenario == "markdown" && answer.Document.Blocks.Count != PARAGRAPHS + 1 ||
            scenario == "checklist" &&
                answer.Document.Blocks.FirstBlock is not BlockUIContainer { Child: ChecklistCard })
        {
            throw new InvalidOperationException($"Failed to render the {scenario} fixture.");
        }
    }

    private static FlowDocumentScrollViewer? FindAnswer(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            var view = child as FlowDocumentScrollViewer ?? FindAnswer(child);
            if (view is not null)
            {
                return view;
            }
        }

        return null;
    }

    internal static async Task SettleAsync()
    {
        await Task.Delay(_settleTime);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    internal void Append(string scenario, int turn)
    {
        var transcript = _model.Transcript;
        string question = $"Review batch {turn}.";
        transcript.Begin();
        transcript.Message("You", question, MessageKind.User);
        transcript.Detail("Model", "Reading", $"Reading batch {turn}.");
        transcript.Detail("Tool", "Completed", $"Calculated totals for batch {turn}.");
        string answer = scenario switch
        {
            "plain" => $"Batch {turn} contains 24 items.",
            "markdown" => $"## Batch {turn}\n\n" + _markdown,
            "checklist" => CHECKLIST,
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        transcript.Message("SealBot", answer, MessageKind.Answer, question);
    }

    internal async Task ResetAsync()
    {
        await _model.NewChat.ExecuteAsync();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (!_model.Welcome || _model.Transcript.Entries.Count != 0)
        {
            throw new InvalidOperationException("The transcript did not reset.");
        }
    }

    internal static async Task<double> TimeAsync(Action action)
    {
        long start = Stopwatch.GetTimestamp();
        action();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    private void Record(string phase, int turns, List<double> samples)
    {
        var list = _window.TranscriptList;
        if (list.Items.Count != turns * ITEMS_PER_TURN)
        {
            throw new InvalidOperationException("The displayed transcript does not match the scenario.");
        }

        int realized = Enumerable.Range(0, list.Items.Count)
            .Count(index => list.ItemContainerGenerator.ContainerFromIndex(index) is not null);
        var scroll = (ScrollViewer)VisualTreeHelper.GetChild(list, 0);
        double remaining = scroll.ScrollableHeight - scroll.VerticalOffset;
        if (turns > 0 && (remaining > END_TOLERANCE ||
            list.ItemContainerGenerator.ContainerFromIndex(list.Items.Count - 1) is null ||
            turns == TOTAL_TURNS && realized == list.Items.Count))
        {
            throw new InvalidOperationException(
                $"Unexpected layout at {phase} ({turns} turns, {realized} containers, {remaining} pixels to end).");
        }
        _rows.Add(Measurement.Capture(_process, phase, samples, turns, realized));
    }

    private const double END_TOLERANCE = 1;
    private const int NARROW_WIDTH = 720;
    private static readonly TimeSpan _settleTime = TimeSpan.FromSeconds(1);
    private const int TOTAL_TURNS = 100;
    private const int EARLY_TURNS = 10;
    private const int MID_TURNS = 50;
    private const int ITEMS_PER_TURN = 3;
    private const int PARAGRAPHS = 40;
    private const string CHECKLIST = """
        ```checklist
        {"title":"Batch","items":["Review quantities","Confirm totals","File the report","Notify the team"]}
        ```
        """;
    private static readonly string _markdown = string.Join("\n\n", Enumerable.Range(1, PARAGRAPHS).Select(index =>
        $"**Section {index}**. Compare the measured quantity with the previous batch. " +
        "Record the change in the totals and explain the difference. " +
        "Keep the original units and the source of each measurement."));
    private readonly List<Measurement> _rows = [];
    private readonly MainWindow _window;
    private readonly ConversationViewModel _model;
    private readonly Process _process;
}
