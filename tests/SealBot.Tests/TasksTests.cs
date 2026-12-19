using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Teams;
using Xunit;

namespace SealBot.Tests;

public sealed class TasksTests : IDisposable
{
    [Fact]
    public async Task FreezesRankedResearchFilesAfterConsentAsync()
    {
        string file = Path.Combine(_root.FullName, "rail.md");
        File.WriteAllText(file, "Rail allowance");
        File.WriteAllText(Path.Combine(_root.FullName, "private.txt"), "Other");
        var index = new LibraryIndex(new LibraryEntry("Travel", [], null)
        {
            Folder = _root.FullName,
            Indexed = true
        }, Path.Combine(_root.FullName, "cache"));
        var setup = new WorkSetup { Research = new ResearchBrief("scope", "goal", "report") };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ResearchInputs.PrepareAsync(setup, "rail", index, _ => false, default));
        var approved = await ResearchInputs.PrepareAsync(setup, "rail", index, message =>
        {
            Assert.Contains("rail.md", message);
            Assert.DoesNotContain("private.txt", message);
            return true;
        }, default);
        Assert.Equal(file, Assert.Single(approved.Knowledge));
        Assert.Equal(file, Assert.Single(approved.IndexedSources).Path);
    }

    [Fact]
    public void TaskFileSelectionsAreIndependentOfCallerArrays()
    {
        string[] paths = ["first"];
        var setup = new WorkSetup { Files = paths, Knowledge = paths };
        paths[0] = "second";
        setup.Files[0] = "third";
        setup.Knowledge[0] = "fourth";
        Assert.Equal("first", Assert.Single(setup.Files));
        Assert.Equal("first", Assert.Single(setup.Knowledge));
    }

    [Fact]
    public async Task SwitchingTasksRequiresConsentToDiscardUnsavedStepsAsync()
    {
        using var services = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var repository = services.GetRequiredService<IWorkRepository>();
        repository.Create(Example());
        repository.Create(Example() with { Name = "other" });
        var panel = new TasksViewModel(services.GetRequiredService<IWorkStore>(), Catalog,
            services.GetRequiredService<IWorkResultExporter>(), (_, _) => throw new InvalidOperationException());
        await panel.Refresh.ExecuteAsync();
        var original = panel.Items.Single(item => item.Name == "sample");
        var other = panel.Items.Single(item => item.Name == "other");
        panel.Selected = original;
        await panel.Edit.ExecuteAsync();
        panel.Pending = "My edits";
        int prompts = 0;
        panel.Confirm = _ => ++prompts > 2;
        await panel.Refresh.ExecuteAsync();
        panel.Selected = other;
        await panel.New.ExecuteAsync();
        Assert.Same(original, panel.Selected);
        Assert.True(panel.Editing);
        Assert.Equal("My edits", panel.Pending);
        Assert.Equal(2, prompts);
        panel.Selected = other;
        Assert.Same(other, panel.Selected);
        Assert.False(panel.Editing);
        await panel.Edit.ExecuteAsync();
        await panel.New.ExecuteAsync();
        Assert.True(panel.Creating);
        Assert.Equal(3, prompts);
        Assert.Equal("Summarize", repository.Read("sample").Steps[^1]);
    }

    [Fact]
    public async Task TaskWritesAreSerializedAndDrainedOnShutdownAsync()
    {
        using var services = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var panel = new TasksViewModel(services.GetRequiredService<IWorkStore>(), Catalog,
            services.GetRequiredService<IWorkResultExporter>(), (_, _) => throw new InvalidOperationException());
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var write = panel.WriteAsync(() => pending.Task);
        Assert.False(panel.Idle);
        Assert.False(panel.Board.Remove.CanExecute(null));
        await panel.WriteAsync(() => throw new InvalidOperationException("Duplicate"));
        Assert.Empty(panel.Message);
        var stop = panel.StopAsync();
        Assert.False(stop.IsCompleted);
        pending.SetResult();
        await Task.WhenAll(write, stop).WaitAsync(DelayedCatalog.TimeoutLimit);
        Assert.True(panel.Idle);
    }

    [Fact]
    public async Task EditAndCancelOperateOnlyOnTheSelectedTaskAsync()
    {
        using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var store = storeServices.GetRequiredService<IWorkStore>();
        var repository = storeServices.GetRequiredService<IWorkRepository>();
        repository.Create(Example());
        var panel = new TasksViewModel(store, Catalog,
            storeServices.GetRequiredService<IWorkResultExporter>(), (_, _) => throw new InvalidOperationException());
        Assert.True(panel.Creating);
        await panel.Refresh.ExecuteAsync();
        panel.Selected = Assert.Single(panel.Items);
        Assert.Equal(0.5, panel.Progress);
        panel.ShowMetrics = true;
        Assert.False(panel.ShowResults);
        Assert.Contains("Cost unknown", panel.Usage);
        Assert.Contains("Limits", panel.Budget);
        panel.ShowMetrics = false;
        Assert.Contains("Receipt", panel.Details);
        await panel.Edit.ExecuteAsync();
        Assert.Equal("Summarize", panel.Pending);
        Assert.False(panel.Resume.CanExecute(null));
        panel.Pending = "Check scope" + Environment.NewLine + "Report";
        await panel.Edit.ExecuteAsync();
        Assert.Equal(3, store.Get("sample").Steps.Length);
        Assert.Equal("Receipt", Assert.Single(store.Get("sample").Results));
        panel.Confirm = _ => false;
        await panel.Cancel.ExecuteAsync();
        Assert.True(panel.Resume.CanExecute(null));
        panel.Confirm = _ => true;
        await panel.Cancel.ExecuteAsync();
        Assert.False(panel.Resume.CanExecute(null));
        Assert.False(panel.Edit.CanExecute(null));
        Assert.Equal(WorkState.Cancelled, store.Get("sample").State);
        var cancelled = Assert.Single(panel.Items);
        Assert.Equal(WorkState.Cancelled, cancelled.State);
        await panel.New.ExecuteAsync();
        panel.Selected = cancelled;
        Assert.False(panel.Resume.CanExecute(null));
        Assert.False(panel.Edit.CanExecute(null));
    }

    [Fact]
    public async Task OnlyCompletedTasksCanExportToANewFileAsync()
    {
        using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var store = storeServices.GetRequiredService<IWorkStore>();
        var repository = storeServices.GetRequiredService<IWorkRepository>();
        repository.Create(Example() with { State = WorkState.Completed, Results = ["Receipt", "Final"] });
        string path = Path.Combine(_root.FullName, "answer.md");
        var panel = new TasksViewModel(store, Catalog,
            storeServices.GetRequiredService<IWorkResultExporter>(), (_, _) =>
            throw new InvalidOperationException())
        { PickOutput = () => path };
        await panel.Refresh.ExecuteAsync();
        panel.Selected = Assert.Single(panel.Items);
        await panel.Export.ExecuteAsync();
        Assert.Equal("Final", File.ReadAllText(path));
        await File.WriteAllTextAsync(path, "Keep");
        await panel.Export.ExecuteAsync();
        Assert.Equal("Keep", File.ReadAllText(path));
        Assert.False(panel.Resume.CanExecute(null));
        await panel.New.ExecuteAsync();
        Assert.True(panel.PlanOnly);
        Assert.False(panel.Web);
        Assert.False(panel.Start.CanExecute(null));
        panel.Name = "local-task";
        panel.Goal = "Summarize";
        Assert.True(panel.Start.CanExecute(null));
        Assert.False(panel.Export.CanExecute(null));
    }

    [Fact]
    public async Task ClosingTheDeskCancelsItsWorkerAndWaitsForShutdownAsync()
    {
        using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var store = storeServices.GetRequiredService<IWorkStore>();
        var worker = new WaitingWorker();
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Services.AddSingleton(store);
        builder.Services.AddSingleton(storeServices.GetRequiredService<IWorkResultExporter>());
        builder.Services.AddSingleton<IWorkEngine>(worker);
        var desk = new TaskDesk(Catalog, _ => builder.Build());
        await desk.StartAsync(default);
        desk.Model.Name = "study";
        desk.Model.Goal = "Compare";
        var run = desk.Model.Start.ExecuteAsync();
        await worker.Started.Task.WaitAsync(_workerStartTimeout);
        Assert.False(desk.Model.Idle);
        Assert.False(desk.Model.Start.CanExecute(null));
        await desk.DisposeAsync();
        await run;
        Assert.True(desk.Model.Idle);
        Assert.True(worker.Cancelled);
    }

    [Fact]
    public async Task AnsweringAQuestionLeavesTaskPausedAsync()
    {
        using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var store = storeServices.GetRequiredService<IWorkStore>();
        var repository = storeServices.GetRequiredService<IWorkRepository>();
        repository.Create(Example() with
        {
            State = WorkState.WaitingForInput,
            PendingDraft = new WorkDraft("Draft", new WorkEvidence { Step = 2, Questions = ["Which year?"] },
                "Input")
        });
        var panel = new TasksViewModel(store, Catalog,
            storeServices.GetRequiredService<IWorkResultExporter>(), (_, _) => throw new InvalidOperationException());
        await panel.Refresh.ExecuteAsync();
        panel.Selected = Assert.Single(panel.Items);
        Assert.False(panel.Resume.CanExecute(null));
        Assert.False(panel.Answer.CanExecute(null));
        Assert.Equal("Which year?", panel.Question);
        panel.Reply = "2024";
        await panel.Answer.ExecuteAsync();
        Assert.True(panel.Resume.CanExecute(null));
        Assert.False(panel.Waiting);
        Assert.Equal("2024", Assert.Single(store.Get("sample").Replies).Answer);
    }

    [Fact]
    public async Task NavigatesFromReportToMatchedSourceAndResetsBetweenTasksAsync()
    {
        using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var store = storeServices.GetRequiredService<IWorkStore>();
        var repository = storeServices.GetRequiredService<IWorkRepository>();
        repository.Create(Example() with
        {
            State = WorkState.Completed,
            Results = ["First", "Total 6"],
            Evidence =
            [
                new WorkEvidence
                {
                    Step = 1, Sources = [new WorkSource("S1.1", "calculator", "calculator", "6", "2 * 3 = 6")],
                    Assumptions = ["January only"]
                },
                new WorkEvidence { Step = 2, Claims = [new WorkClaim("Total 6", "6", "S1.1")] }
            ]
        });
        var panel = new TasksViewModel(store, Catalog,
            storeServices.GetRequiredService<IWorkResultExporter>(), (_, _) => throw new InvalidOperationException());
        await panel.Refresh.ExecuteAsync();
        panel.Selected = Assert.Single(panel.Items);
        Assert.True(panel.ShowOverview);
        panel.Section = "Findings";
        Assert.Contains("January only", panel.Notes);
        panel.Section = "Report";
        Assert.Equal("Total 6", panel.Report);
        Assert.Single(panel.Claims);
        await panel.InspectSource.ExecuteAsync("missing");
        Assert.True(panel.ShowReport);
        await panel.InspectSource.ExecuteAsync("S1.1");
        Assert.True(panel.ShowEvidence);
        Assert.Equal("6", Assert.Single(panel.Observations).Excerpt);
        Assert.True(panel.Focused);
        await panel.ClearFocus.ExecuteAsync();
        Assert.False(panel.Focused);
        await panel.New.ExecuteAsync();
        Assert.True(panel.ShowOverview);
        Assert.Empty(panel.Observations);
    }

    [Fact]
    public async Task DashboardSchedulesOnlyReviewedPlansAndRemovesFutureRunsAsync()
    {
        using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var store = storeServices.GetRequiredService<IWorkStore>();
        var repository = storeServices.GetRequiredService<IWorkRepository>();
        repository.Create(Example() with
        {
            Results = [],
            Requests = 1,
            Tokens = 23,
            Timeline = [new WorkRequest { Number = 1, Step = 1, Total = 23, Duration = TimeSpan.Zero }]
        });
        var panel = new TasksViewModel(store, Catalog,
            storeServices.GetRequiredService<IWorkResultExporter>(), (_, _) => throw new InvalidOperationException());
        await panel.Refresh.ExecuteAsync();
        panel.Selected = Assert.Single(panel.Items);
        var board = panel.Board;
        board.Page = "Automations";
        await board.Loading;
        board.Due = "2027-01-04 08:15";
        Assert.Equal(["once", "daily", "weekly"], board.Frequencies);
        Assert.Equal("once", board.Frequency);
        board.Frequency = "weekly";
        var selected = panel.Selected!;
        panel.Selected = selected with { ReviewPlan = true };
        Assert.False(board.CanSchedule);
        panel.Selected = selected;
        Assert.True(board.CanSchedule);
        await board.Schedule.ExecuteAsync();
        Assert.Empty(store.Schedules());
        panel.Confirm = _ => true;
        await board.Schedule.ExecuteAsync();
        Assert.Equal("weekly", Assert.Single(board.Schedules).Frequency);
        await board.Remove.ExecuteAsync(Assert.Single(board.Schedules));
        Assert.Empty(store.Schedules());
        board.Page = "Usage";
        await board.Loading;
        Assert.Contains("23 tokens", board.Totals);
        Assert.Contains("1 request ", board.Totals);
        Assert.Contains("Cost unknown", board.Totals);
        Assert.Single(board.Runs);
        await board.Open.ExecuteAsync(panel.Selected);
        Assert.True(board.Tasks);
    }

    [Fact]
    public async Task AdaptiveUsesOnlyLocalFilesAndPreservesManualChoicesAsync()
    {
        using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var store = storeServices.GetRequiredService<IWorkStore>();
        var panel = new TasksViewModel(store, Catalog,
            storeServices.GetRequiredService<IWorkResultExporter>(), (_, _) => throw new InvalidOperationException())
        {
            Parallel = true,
            Web = true,
            Mcp = true,
            Profile = "notes",
            Validate = true,
            PickFiles = () => ["a.pdf", "b.txt"]
        };
        Assert.True(panel.ManualOptions);
        await panel.Attach.ExecuteAsync();
        panel.Adaptive = true;
        Assert.False(panel.ManualOptions);
        var setup = panel.CreateSetup();
        Assert.True(setup.Adaptive);
        Assert.True(setup.PlanOnly);
        Assert.Equal(["a.pdf", "b.txt"], setup.Files);
        Assert.False(setup.Web || setup.Mcp || setup.Validate || setup.Parallel);
        Assert.Null(setup.Profile);
        panel.Adaptive = false;
        var manual = panel.CreateSetup();
        Assert.True(manual.Web && manual.Mcp && manual.Validate && manual.Parallel);
        Assert.Equal("notes", manual.Profile);
        Assert.False(manual.Adaptive);
    }

    [Fact]
    public async Task ShowsPersistedStrategyAndResetsOnNewTaskAsync()
    {
        using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var store = storeServices.GetRequiredService<IWorkStore>();
        var repository = storeServices.GetRequiredService<IWorkRepository>();
        repository.Create(Example() with
        {
            Validate = true,
            Route = new WorkRoute(WorkStrategy.CheckedSequential, "One worker.")
        });
        var panel = new TasksViewModel(store, Catalog,
            storeServices.GetRequiredService<IWorkResultExporter>(), (_, _) => throw new InvalidOperationException());
        await panel.Refresh.ExecuteAsync();
        panel.Selected = Assert.Single(panel.Items);
        Assert.True(panel.Adaptive);
        Assert.Contains("Checked sequential", panel.RouteDescription);
        Assert.Contains("One worker.", panel.RouteDescription);
        await panel.New.ExecuteAsync();
        Assert.False(panel.Adaptive);
        Assert.Empty(panel.RouteDescription);
        Assert.False(panel.Validate);
    }

    [Fact]
    public async Task SupersededPageReadsCannotOverwriteTheLatestSnapshotAsync()
    {
        using var services = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var catalog = new DelayedCatalog();
        var panel = new TasksViewModel(services.GetRequiredService<IWorkStore>(), catalog,
            services.GetRequiredService<IWorkResultExporter>(), (_, _) => throw new InvalidOperationException());
        panel.Board.Page = "Knowledge";
        var first = panel.Board.Loading;
        try
        {
            await catalog.Started.Task.WaitAsync(DelayedCatalog.TimeoutLimit);
            services.GetRequiredService<IWorkRepository>().Create(Example());
            panel.Board.Page = "Tasks";
            await panel.Board.Loading.WaitAsync(DelayedCatalog.TimeoutLimit);
            Assert.Single(panel.Items);
            Assert.Single(panel.Board.Runs);
            Assert.False(first.IsCompleted);
        }
        finally
        {
            catalog.Resume.TrySetResult();
            await panel.StopAsync().WaitAsync(DelayedCatalog.TimeoutLimit);
        }
        Assert.True(first.IsCompleted);
        Assert.Single(panel.Board.Runs);
    }

    [Fact]
    public async Task DeepResearchDefaultsValidateBeforeDispatchAsync()
    {
        using var services = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        bool dispatched = false;
        var panel = new TasksViewModel(services.GetRequiredService<IWorkStore>(), Catalog,
            services.GetRequiredService<IWorkResultExporter>(), (_, _) =>
            {
                dispatched = true;
                throw new InvalidOperationException();
            })
        {
            Name = "deep",
            Goal = "Compare",
            Deep = true,
            Allowance = "1",
            Ceiling = "0.50"
        };
        var setup = panel.CreateSetup();
        Assert.True(setup.Parallel && setup.PlanOnly && setup.Validate);
        Assert.Equal(0.5m, setup.Research?.MaxUsd);
        Assert.Equal(1, setup.Research?.MaxReplans);
        Assert.Equal(1, setup.Research?.MaxCorrections);
        panel.AllowCorrection = false;
        Assert.Equal(0, panel.CreateSetup().Research?.MaxCorrections);
        panel.Ceiling = "0,50";
        await panel.Start.ExecuteAsync();
        Assert.False(dispatched);
        Assert.Contains("decimal point", panel.Message);
        Assert.True(panel.Idle);
    }

    [Fact]
    public void ProjectMemoryRequiresOptInAndGapsStayVisible()
    {
        var project = ResearchProject.Create("Fares") with { Details = new ProjectDetails { Memory = "Private" } };
        var snapshot = new ResearchSnapshot(project, []);
        Assert.DoesNotContain("Private", ResearchInputs.Context(snapshot, false));
        Assert.Contains("Private", ResearchInputs.Context(snapshot, true));
        var stopped = Example() with
        {
            Research = new ResearchBrief("scope", "criteria", "report") { Project = project.Name },
            Review = new ResearchReview(false, "Missing date")
        };
        string summary = ResearchOverview.Describe(stopped);
        Assert.Contains("Fares", summary);
        Assert.Contains("Gap", summary);
        Assert.Contains("Action needed", summary);
        Assert.Contains("Missing date", summary);
        Assert.Empty(ResearchOverview.Describe(Example()));
    }

    [Fact]
    public Task DesktopToggleShowsBriefAndRequestsApprovalAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        using var services = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var model = new TasksViewModel(services.GetRequiredService<IWorkStore>(), Catalog,
            services.GetRequiredService<IWorkResultExporter>(), (_, _) => throw new InvalidOperationException());
        var fixture = new ChatFixture();
        var window = new TasksWindow(model, fixture.Skills, fixture.Attachments, fixture.Inputs);
        try
        {
            // Drain the initial DataBind queue on this STA without showing a window.
            var priority = System.Windows.Threading.DispatcherPriority.Background;
            window.Dispatcher.Invoke(() => { }, priority);
            var toggle = window.ResearchModeToggle;
            var fields = window.ResearchFields;
            Assert.Same(model, fields.DataContext);
            Assert.False(model.Deep);
            Assert.Equal(System.Windows.Visibility.Collapsed, fields.Visibility);
            var check = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty;
            toggle.SetCurrentValue(check, true);
            window.Dispatcher.Invoke(() => { }, priority);
            Assert.True(model.Deep);
            Assert.Equal(System.Windows.Visibility.Visible, fields.Visibility);
            Assert.Equal("Prepare plan", model.StartLabel);
            Assert.False(model.CreateSetup().Research!.Team);
            var overrideRoute = new AgentRoute(AgentRole.Planner, "responses", "planner-model");
            model.Confirm = _ => false;
            Assert.Throws<OperationCanceledException>(() => model.ConfirmRoutes([overrideRoute], null));
            model.Confirm = prompt => prompt.Contains("planner-model");
            model.ConfirmRoutes([overrideRoute], SynchronizationContext.Current);
            window.AgentTeamToggle.SetCurrentValue(check, true);
            window.Dispatcher.Invoke(() => { }, priority);
            Assert.True(model.CreateSetup().Research!.Team);
            model.Selected = Example() with
            {
                Research = model.CreateSetup().Research,
                Timeline = [new WorkRequest { Step = 1, Role = AgentRole.Researcher, Total = 7,
                    Tools = 1, ToolNames = ["calculator"] }],
                AgentRoutes = [new AgentRoute(AgentRole.Researcher, "responses", "lookup-model")]
            };
            model.Section = "Team";
            window.Dispatcher.Invoke(() => { }, priority);
            Assert.Equal(System.Windows.Visibility.Visible, window.AgentTeamPanel.Visibility);
            Assert.Contains("1/2 steps accepted", model.TeamSummary);
            var worker = Assert.Single(model.Agents, entry => entry.Title.Contains("Researcher"));
            Assert.Contains("lookup-model", worker.Route);
            Assert.Contains("7 tokens", worker.Usage);
            Assert.Equal("calculator", worker.Calls);
            Assert.Equal("Receipt", worker.Result);
            Assert.Equal("Accepted", worker.Status);
            model.Section = "Quality";
            window.Dispatcher.Invoke(() => { }, priority);
            Assert.Equal(System.Windows.Visibility.Visible, window.ResearchQualityPanel.Visibility);
            Assert.Equal(System.Windows.Visibility.Collapsed, window.AgentTeamPanel.Visibility);
            model.Section = "Plan";
            window.Dispatcher.Invoke(() => { }, priority);
            Assert.Equal(System.Windows.Visibility.Collapsed, window.ResearchQualityPanel.Visibility);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public async Task QualityPanelLinksFailedJudgmentsToTheRightSourceAsync()
    {
        using var services = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var panel = new TasksViewModel(services.GetRequiredService<IWorkStore>(), Catalog,
            services.GetRequiredService<IWorkResultExporter>(), (_, _) => throw new InvalidOperationException());
        Assert.DoesNotContain("Quality", panel.Sections);
        Assert.DoesNotContain("Team", panel.Sections);
        panel.Selected = Example() with
        {
            Research = new ResearchBrief("Selected files", "Check cost", "Summary"),
            Review = new ResearchReview(false, "Missing currency")
            {
                Claims = [new ResearchJudgment(1, false, "Period changed")]
            },
            Evidence =
            [
                new WorkEvidence
                {
                    Step = 1,
                    Sources = [new WorkSource("S1.1", "reader", "terms.txt", "Monthly fee", "", true)],
                    Claims = [new WorkClaim("Annual fee", "Monthly fee", "S1.1")]
                }
            ]
        };
        panel.Section = "Quality";
        Assert.True(panel.ShowQuality);
        Assert.Contains("0/1 claims supported", panel.QualitySummary);
        Assert.Contains("tokens", panel.QualityBudget);
        var failed = Assert.Single(panel.QualityRows, row => row.Label.Contains("Unsupported"));
        Assert.True(failed.Attention);
        Assert.Equal("Period changed", failed.Explanation);
        await panel.InspectSource.ExecuteAsync(failed.Reference);
        Assert.True(panel.ShowEvidence);
        Assert.Equal("Monthly fee", Assert.Single(panel.Observations).Excerpt);
        await panel.New.ExecuteAsync();
        Assert.Empty(panel.QualityRows);
        Assert.DoesNotContain("Quality", panel.Sections);
        Assert.DoesNotContain("Team", panel.Sections);
    }

    private static WorkItem Example() => new()
    {
        Policy = WorkExecutionPolicy.Capture(new()),
        Name = "sample",
        Goal = "Check",
        Model = "fixture",
        Provider = "responses",
        Limits = new WorkOptions(),
        Steps = ["Read", "Summarize"],
        Results = ["Receipt"],
        State = WorkState.Paused
    };

    private ILibraryCatalog Catalog => new LibraryCatalog(Path.Combine(_root.FullName, "libraries.json"));

    public void Dispose() => _root.Delete(true);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    private static readonly TimeSpan _workerStartTimeout = TimeSpan.FromSeconds(5);
}
