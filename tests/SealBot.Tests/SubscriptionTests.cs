using System.IO;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Turns;
using Xunit;

namespace SealBot.Tests;

public sealed class SubscriptionTests
{
    [Fact]
    public async Task AdapterMutationsCannotChangeTheDisplayedCatalogAsync()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var output = new StringWriter();
            await using var model = Create(folder.FullName, new ChatFixture(), output);
            await model.RestoreProviderAsync();
            var efforts = new List<string> { "high" };
            var selected = new ChatModel("example", "Example", true) { Efforts = [.. efforts] };
            var models = new List<ChatModel> { selected };
            model.ApplyModels(models);
            models.Clear();
            efforts.Clear();
            Assert.Same(selected, Assert.Single(model.Models));
            Assert.Equal("high", Assert.Single(model.Model!.Efforts));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task BrokenPreferencesStillDiscoverSubscriptionAndRequireExplicitChoicesAsync()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string provider = Path.Combine(folder.FullName, "provider.txt");
            string models = Path.Combine(folder.FullName, "models.json");
            File.WriteAllText(provider, "");
            File.WriteAllText(models, "{");
            using var output = new StringWriter();
            await using var model = Create(folder.FullName, new ChatFixture(), output);
            await model.RestoreProviderAsync();
            model.Draft = "Question";
            Assert.NotNull(model.Account);
            Assert.False(model.ApiMode);
            Assert.True(model.ChooseProvider);
            Assert.True(model.ChooseNewModel);
            Assert.False(model.Send.CanExecute(null));
            await Assert.ThrowsAsync<InvalidOperationException>(() => model.TaskProviderAsync());
            Assert.Equal("", File.ReadAllText(provider));
            Assert.True(model.SwitchProvider(false));
            Assert.False(model.Send.CanExecute(null));
            Assert.Equal("{", File.ReadAllText(models));
            model.ChooseModel(model.Models.Last(), "high");
            Assert.True(model.Send.CanExecute(null));
            Assert.NotNull(await model.TaskProviderAsync());
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task HeaderTracksTheActiveConversationAndDetachesOnUnloadAsync()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var output = new StringWriter();
            await using var model = Create(folder.FullName, new ChatFixture(), output);
            await model.RestoreProviderAsync();
            await AnswerViewTests.OnDesktopAsync(() =>
            {
                var control = new SubscriptionControl { DataContext = model };
                control.Resources["Muted"] = System.Windows.Media.Brushes.Gray;
                control.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.FrameworkElement.LoadedEvent));
                Assert.Equal("ChatGPT Plus", control.ProviderLabel.Text);
                Assert.Equal(System.Windows.Visibility.Visible, control.SubscriptionBar.Visibility);
                control.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                Assert.Same(control.ModelButton, control.ModelsMenu.PlacementTarget);
                model.ChooseModel(model.Models.Last(), "high");
                Assert.Equal("Other", control.ModelLabel.Text);
                Assert.Equal("High", control.EffortLabel.Text);
                control.DataContext = null;
                Assert.Equal(System.Windows.Visibility.Collapsed, control.Visibility);
                control.DataContext = model;
                Assert.Equal(System.Windows.Visibility.Visible, control.Visibility);
                control.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.FrameworkElement.UnloadedEvent));
                Assert.True(model.SwitchProvider(true));
                Assert.Equal("ChatGPT Plus", control.ProviderLabel.Text);
                control.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.FrameworkElement.LoadedEvent));
                Assert.Equal("OpenAI API", control.ProviderLabel.Text);
                Assert.Equal(System.Windows.Visibility.Collapsed, control.SubscriptionBar.Visibility);
                control.DataContext = null;
            });
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task AccountChangeBlocksTheTurnAndClearsHistoryAndAttachmentsAsync()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var output = new StringWriter();
            string account = "a@example.org";
            string path = Path.Combine(folder.FullName, "private-alpha.txt");
            File.WriteAllText(path, "Alpha confidential attachment");
            var desktop = new DesktopFixture { Files = [path] };
            await using var model = DesktopFixture.Create(
                feedback => new ChatSession(feedback, DesktopFixture.Inputs, AgentHost.ConnectAsync, services =>
                    services.AddSingleton(Options.Create(new SessionOptions { DirectoryPath = folder.FullName }))),
                desktop, new SynchronizationContext(), folder.FullName,
                () => ChatServer(account, Guid.NewGuid().ToString("D"), output));
            await model.RestoreProviderAsync();
            await model.Attach.ExecuteAsync();
            model.Draft = "PrivateAlphaMessage";
            await model.Send.ExecuteAsync();
            Assert.Contains("turn/start", output.ToString());
            Assert.Contains("private-alpha.txt", output.ToString());
            Assert.Contains(model.Transcript.Entries.OfType<ChatMessage>(), item => item.Kind == MessageKind.Answer);
            output.GetStringBuilder().Clear();
            account = "b@example.org";
            model.Draft = "BravoFollowup";
            await model.Send.ExecuteAsync();
            Assert.DoesNotContain("turn/start", output.ToString());
            Assert.DoesNotContain("thread/", output.ToString());
            var error = Assert.Single(model.Transcript.Entries.OfType<ChatMessage>());
            Assert.Equal(MessageKind.Error, error.Kind);
            Assert.Contains("account changed", error.Text);

            model.Draft = "NewQuestion";
            await model.Send.ExecuteAsync();
            Assert.Contains("NewQuestion", output.ToString());
            Assert.DoesNotContain("PrivateAlphaMessage", output.ToString());
            Assert.DoesNotContain("BravoFollowup", output.ToString());
            Assert.DoesNotContain("private-alpha.txt", output.ToString());
            Assert.Equal(account, model.Account);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task RecreatedConversationUsesSavedSelectionAndSharedResearchCommandsAsync()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var output = new StringWriter();
            var session = new ChatFixture();
            await using (var first = Create(folder.FullName, session, output))
            {
                await first.RestoreProviderAsync();
                Assert.False(first.ApiMode);
                Assert.True(first.ManageLibrary.CanExecute(null));
                Assert.True(first.ManageMemory.CanExecute(null));
                Assert.True(first.Attach.CanExecute(null));
                Assert.True(first.Connect.CanExecute(null));
                Assert.Equal("default", first.Model?.Id);
                first.ChooseModel(first.Models.Last(), "high");
                var background = await first.TaskProviderAsync();
                Assert.Equal("other", background?.Model);
                Assert.Equal("high", background?.Effort);
                first.Draft = "Keep this draft";
                await first.SelectProvider.ExecuteAsync("ApiChoice");
                Assert.True(first.ApiMode);
                Assert.Null(await first.TaskProviderAsync());
                Assert.Equal("other", background?.Model);
                Assert.True(first.ManageLibrary.CanExecute(null));
                Assert.Equal("Keep this draft", first.Draft);
                await first.SelectProvider.ExecuteAsync("ChatChoice");
            }

            await using var second = Create(folder.FullName, session, output);
            await second.RestoreProviderAsync();
            Assert.Equal("other", second.Model?.Id);
            Assert.Equal("high", second.Effort);
            second.Draft = "Hello";
            await second.Send.ExecuteAsync();
            Assert.Equal("Hello", Assert.Single(session.Requests).Text);
            Assert.Equal("other", session.Subscription?.Model);
            Assert.Equal("high", session.Subscription?.Effort);
            await second.NewChat.ExecuteAsync();
            Assert.Equal(1, session.Resets);
            Assert.False(second.Transcript.HasContent);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task TasksWaitForTheRestoredChatGptSelectionAsync()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "provider.txt"), "chatgpt");
            using var output = new StringWriter();
            await using var model = Create(folder.FullName, new ChatFixture(), output);
            Assert.True(model.ApiMode);
            var pending = model.TaskProviderAsync();
            Assert.False(pending.IsCompleted);
            await model.RestoreProviderAsync();
            Assert.Equal("default", (await pending)?.Model);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndexedLibraryOnlySendsSelectedDocumentAndLocatedTextAsync(bool follow)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string root = folder.FullName;
            string guide = Path.Combine(root, "rules.md");
            string other = Path.Combine(root, "excluded.txt");
            string policy = Path.Combine(root, "international.md");
            string exceptions = Path.Combine(root, "exceptions.md");
            File.WriteAllText(guide, "Reimbursement requires receipts. See international.md.");
            File.WriteAllText(policy, "International rules: see exceptions.md.");
            File.WriteAllText(exceptions, "Rail cap: 70 EUR");
            string thread = Guid.NewGuid().ToString("D");
            File.WriteAllText(other, "UnrelatedPrivateContent");
            var inputs = new DesktopInputLoader(Path.Combine(root, "cache"));
            using var output = new StringWriter();
            await using var model = DesktopFixture.Create(
                feedback => new ChatSession(feedback, inputs, AgentHost.ConnectAsync, services =>
                {
                    services.AddSingleton(Options.Create(new SessionOptions { DirectoryPath = root }));
                    services.AddSingleton(Options.Create(new MemoryOptions()));
                }), new DesktopFixture(), new SynchronizationContext(), root,
                () => ChatServer("a@example.org", thread, output, follow ? LibraryReply(output) : null),
                ChatArchive.Open(root));
            await model.RestoreProviderAsync();
            var editor = model.CreateLibraryEditor(new LibraryCatalog(Path.Combine(root, "catalog.json")));
            editor.Name = "Travel";
            editor.SelectFiles = () => [guide, other, policy, exceptions];
            editor.Indexed = true;
            editor.Confirm = _ => true;
            await editor.AddFiles.ExecuteAsync();
            await editor.Activate.ExecuteAsync();
            Assert.True(model.LibraryActive, editor.Message);
            Assert.False(model.History.KeepEvidence);
            model.History.KeepEvidence = follow;
            model.Draft = follow ? "refund" : "Reimbursement";
            await model.Send.ExecuteAsync();
            string request = output.ToString();
            Assert.Contains("turn/start", request);
            Assert.Contains("rules.md", request);
            Assert.Contains("Reimbursement requires receipts", request);
            Assert.DoesNotContain("excluded.txt", request);
            Assert.DoesNotContain("UnrelatedPrivateContent", request);
            Assert.DoesNotContain(folder.Name, request);
            var answer = Assert.Single(model.Transcript.Entries.OfType<ChatMessage>(),
                item => item.Kind == MessageKind.Answer);
            var identity = ProviderIdentity.Codex(null, ProviderIdentity.AccountKey("a@example.org"));
            var archive = ChatArchive.Open(root);
            var header = Assert.Single(archive.List(identity, false, ""));
            var saved = Assert.Single(archive.Read(identity, header).Turns);
            Assert.Equal(follow, saved.Evidence is not null);
            if (follow)
            {
                Assert.NotNull(answer.Retrieval);
                var store = Assert.IsAssignableFrom<IWorkspaceStore>(archive);
                store.SaveProject(identity, ResearchProject.Create("Travel") with { Chats = [header] });
                var snapshot = store.Capture(identity, Assert.Single(store.Projects(identity)));
                var cited = Assert.Single(snapshot.Links, item => item.Citation is not null);
                Assert.Equal("L3", cited.Reference);
                Assert.Equal("L2", cited.Parent);
                Assert.Equal("matched", cited.Citation!.Verdict.Status);
                Assert.NotNull(cited.Version);
                await model.ShowHistory.ExecuteAsync();
                model.History.Selected = header;
                await model.History.Open.ExecuteAsync();
                var restored = Assert.Single(model.Transcript.Entries.OfType<ChatMessage>(),
                    item => item.Kind == MessageKind.Answer);
                Assert.Equal(3, restored.References.Length);
                Assert.NotNull(restored.Retrieval);
                Assert.Contains("not checked", restored.Retrieval.Labels[2]);
                Assert.Equal(4, answer.Retrieval.Steps.Length);
                Assert.Equal(3, answer.References.Length);
                Assert.Contains("L3 via L2 · cited · exceptions.md", answer.Retrieval.Labels[2]);
                Assert.Equal("matched", Assert.Single(answer.Retrieval.Citations).Verdict.Status);
                Assert.Contains("Rail cap: 70 EUR", request);
                Assert.Contains("matched", request);
                return;
            }
            Assert.Equal("Text · offset 0", Assert.Single(answer.References).Location);
            Assert.NotNull(answer.Retrieval);
            Assert.Contains("L1 · retrieved · rules.md", Assert.Single(answer.Retrieval.Labels));
            Assert.Empty(answer.Retrieval.Steps);
            Assert.Empty(answer.Retrieval.Citations);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task ManualCompactionStartsANewThreadWithVisibleDataAsync()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var output = new StringWriter();
            await using var model = DesktopFixture.Create(
                feedback => new ChatSession(feedback, DesktopFixture.Inputs, AgentHost.ConnectAsync, services =>
                    services.AddSingleton(Options.Create(new SessionOptions
                    {
                        SessionName = "compact",
                        DirectoryPath = folder.FullName
                    }))), new DesktopFixture(), new SynchronizationContext(), folder.FullName,
                () => ChatServer("a@example.org", Guid.NewGuid().ToString("D"), output));
            await model.RestoreProviderAsync();
            model.Draft = "AuditCollection";
            await model.Send.ExecuteAsync();
            Assert.Contains("turn/start", output.ToString());
            output.GetStringBuilder().Clear();
            model.Draft = "/compact";
            await model.Send.ExecuteAsync();
            Assert.DoesNotContain("turn/start", output.ToString());
            model.Draft = "NextQuestion";
            await model.Send.ExecuteAsync();
            string request = output.ToString();
            Assert.Contains("thread/start", request);
            Assert.DoesNotContain("thread/resume", request);
            Assert.Contains("AuditCollection", request);
            Assert.Contains("NextQuestion", request);
            Assert.DoesNotContain("/compact", request);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task NamedSessionsCheckTheirOwnAccountAndNewChatClearsTheThreadAsync()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            const string firstAccount = "a@example.org";
            const string secondAccount = "b@example.org";
            string firstThread = Guid.NewGuid().ToString("D");
            string secondThread = Guid.NewGuid().ToString("D");
            var alpha = Options.Create(new SessionOptions { SessionName = "alpha", DirectoryPath = folder.FullName });
            var api = new ConversationStore(alpha);
            api.Save(new ResponseId("resp_api"));
            using var output = new StringWriter();
            ConversationViewModel Open(string name, string email, string thread) => DesktopFixture.Create(
                feedback => new ChatSession(feedback, DesktopFixture.Inputs, AgentHost.ConnectAsync, services =>
                    services.AddSingleton(Options.Create(new SessionOptions
                    {
                        SessionName = name,
                        DirectoryPath = folder.FullName
                    }))), new DesktopFixture(), new SynchronizationContext(), folder.FullName,
                () => ChatServer(email, thread, output));
            static async Task SendAsync(ConversationViewModel model)
            {
                model.Draft = "Hello";
                await model.Send.ExecuteAsync();
            }

            await using (var first = Open("alpha", firstAccount, firstThread))
            {
                await first.RestoreProviderAsync();
                await SendAsync(first);
            }
            var codex = new ConversationStore(alpha, true);
            Assert.Equal(CodexChat.BindThread(firstAccount, firstThread), codex.Load()?.Value);
            await using (var beta = Open("beta", secondAccount, secondThread))
            {
                await beta.RestoreProviderAsync();
            }

            await using (var second = Open("alpha", secondAccount, secondThread))
            {
                await second.RestoreProviderAsync();
                output.GetStringBuilder().Clear();
                await SendAsync(second);
                Assert.Contains("\"method\":\"thread/start\"", output.ToString());
                Assert.DoesNotContain("thread/resume", output.ToString());
                Assert.DoesNotContain(firstThread, output.ToString());
                Assert.Equal(CodexChat.BindThread(secondAccount, secondThread), codex.Load()?.Value);

                output.GetStringBuilder().Clear();
                await SendAsync(second);
                Assert.Contains("\"method\":\"thread/resume\"", output.ToString());
                Assert.Contains(secondThread, output.ToString());

                await second.NewChat.ExecuteAsync();
                Assert.Null(codex.Load());
                output.GetStringBuilder().Clear();
                await SendAsync(second);
                Assert.Contains("\"method\":\"thread/start\"", output.ToString());
                Assert.DoesNotContain("thread/resume", output.ToString());
            }
            Assert.Equal("resp_api", api.Load()?.Value);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task ReopeningLocalChatUsesOnlyVisibleHistoryAndLeavesNamedCheckpointAloneAsync()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            const string email = "owner@example.org";
            var archive = ChatArchive.Open(folder.FullName);
            var identity = ProviderIdentity.Codex(null, ProviderIdentity.AccountKey(email));
            var savedFile = new ChatFile("snapshot.txt", "offline sample"u8.ToArray());
            archive.Append(identity, null, new ChatExchange("Old question", "Reviewed answer", ["private citation"],
                identity.Model)
            {
                Files = [savedFile],
                Settings = ChatSettings.Capture(SimpleAgent.Models.Runs.ResearchMode.Single, null, [savedFile])
            });
            var settings = Options.Create(new SessionOptions
            {
                SessionName = "named",
                DirectoryPath = folder.FullName
            });
            var named = new ConversationStore(settings, true);
            string original = CodexChat.BindThread(email, Guid.NewGuid().ToString("D"));
            named.Save(new ResponseId(original));
            using var output = new StringWriter();
            await using var model = DesktopFixture.Create(
                feedback => new ChatSession(feedback, DesktopFixture.Inputs, AgentHost.ConnectAsync,
                    services => services.AddSingleton(settings)),
                new DesktopFixture(), new SynchronizationContext(), folder.FullName,
                () => ChatServer(email, Guid.NewGuid().ToString("D"), output), archive);
            await model.RestoreProviderAsync();
            await model.ShowHistory.ExecuteAsync();
            var history = model.History;
            history.Selected = Assert.Single(history.Items);
            await history.Open.ExecuteAsync();
            Assert.DoesNotContain("turn/start", output.ToString());
            var workspace = Assert.IsAssignableFrom<IWorkspaceStore>(archive);
            workspace.SaveProject(identity, ResearchProject.Create("Review") with
            {
                Chats = [history.Active!],
                Details = new ProjectDetails
                {
                    Memory = "OnlyApprovedFacts",
                    Entries = [new NotebookEntry(Guid.NewGuid(), NotebookKind.Note, "NotebookOnly", false)]
                }
            });
            history.Confirm += _ => true;
            history.WorkspaceRequested += editor => editor.UseMemory.Execute(null);
            await history.Workspace.ExecuteAsync();
            model.Draft = "Continue this";
            await model.Send.ExecuteAsync();
            Assert.Contains("snapshot.txt", output.ToString());
            Assert.Contains("OnlyApprovedFacts", output.ToString());
            Assert.DoesNotContain("NotebookOnly", output.ToString());
            Assert.Contains("Reviewed answer", output.ToString());
            Assert.Contains("Old question", output.ToString());
            Assert.DoesNotContain("private citation", output.ToString());
            Assert.DoesNotContain("thread/resume", output.ToString());
            Assert.Equal(original, named.Load()?.Value);
            Assert.Equal(2, archive.Read(identity, Assert.Single(archive.List(identity, false, ""))).Turns.Length);
            output.GetStringBuilder().Clear();
            await model.ShowHistory.ExecuteAsync();
            await history.StartTemporary.ExecuteAsync();
            model.Draft = "Private turn";
            await model.Send.ExecuteAsync();
            Assert.Contains("Private turn", output.ToString());
            Assert.DoesNotContain("OnlyApprovedFacts", output.ToString());
            Assert.DoesNotContain("snapshot.txt", output.ToString());
            Assert.DoesNotContain("Old question", output.ToString());
            Assert.DoesNotContain("thread/resume", output.ToString());
            Assert.Equal(original, named.Load()?.Value);
            Assert.Empty(archive.List(identity, false, "Private"));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private static string LibraryReply(StringWriter output)
    {
        int turn = output.ToString().Split("turn/start").Length - 1;
        return turn switch
        {
            0 => Reply("library_search", new { query = "refund" }),
            1 => Reply("library_follow", new { reference = "L1", query = "international.md" }),
            2 => Reply("library_follow", new { reference = "L2", query = "exceptions.md" }),
            3 => Reply("library_verify", new { reference = "L3", quote = "Rail cap: 70 EUR" }),
            _ => Reply("__final_answer__", new { }, "\"Rail cap: 70 EUR\" [L3]")
        };

        static string Reply(string action, object input, string answer = "") =>
            JsonSerializer.Serialize(new { action, arguments = JsonSerializer.Serialize(input), answer });
    }

    private static CodexChat ChatServer(string email, string thread, StringWriter output, string? reply = null)
    {
        string[] lines =
        [
            """{"id":1,"result":{}}""",
            JsonSerializer.Serialize(new { id = 2, result = new { account = new { type = "chatgpt",
                email, planType = "plus" } } }),
            JsonSerializer.Serialize(new { id = 3, result = new { thread = new { id = thread },
                data = Array.Empty<object>() } }),
            """{"id":4,"result":{"rateLimits":{}}}""",
            JsonSerializer.Serialize(new
            {
                method = "item/completed", @params = new { item = new
                {
                    type = "agentMessage",
                    text = reply ?? """{"action":"__final_answer__","arguments":"{}","answer":"Hello"}"""
                } }
            }),
            """{"method":"turn/completed","params":{"turn":{"status":"completed"}}}"""
        ];
        return new CodexChat(new StringReader(string.Join('\n', lines)), output);
    }

    private static ConversationViewModel Create(string folder, ChatFixture session, StringWriter output)
    {
        string account = """
            {"id":1,"result":{}}
            {"id":2,"result":{"account":{"type":"chatgpt","email":"EMAIL","planType":"plus"}}}
            """;
        const string catalog = """
            {"id":3,"result":{"data":[{"model":"default","displayName":"Default","isDefault":true},
            {"model":"other","displayName":"Other","isDefault":false,"defaultReasoningEffort":"low",
            "supportedReasoningEfforts":[{"reasoningEffort":"low"},{"reasoningEffort":"high"}]}]}}
            {"id":4,"result":{"rateLimits":{}}}
            """;
        return DesktopFixture.Create(_ => session, new DesktopFixture(), new SynchronizationContext(), folder, () =>
        {
            string body = catalog.Replace(",\r\n", ",").Replace(",\n", ",");
            return new CodexChat(new StringReader(account.Replace("EMAIL", "a@example.org") + "\n" + body), output);
        });
    }
}
