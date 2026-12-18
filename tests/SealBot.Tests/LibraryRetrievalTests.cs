using System.IO;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using Xunit;

namespace SealBot.Tests;

public sealed class LibraryRetrievalTests : IDisposable
{
    [Fact]
    public async Task SearchReturnsOnlyLocatedMatchesWithoutPathsAsync()
    {
        Add("guide.md", "Deployment permissions");
        Add("other.txt", "Separate information");
        var tools = Open();
        var result = await tools.RetrieveAsync(Search("deployment"), default);
        Assert.Null(result.Error);
        Assert.Contains("Deployment permissions", result.Output);
        Assert.DoesNotContain(_root.Name, result.Output);
        Assert.DoesNotContain("Separate information", result.Output);
        Assert.Equal("guide.md", Assert.Single(tools.Passages).Document);
        Assert.Empty(tools.Definitions);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            tools.RetrieveAsync(Search("deployment"), new CancellationToken(true)));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("bad")]
    [InlineData("{\"query\":\" \"}")]
    [InlineData("{\"query\":\"x\",\"path\":\"other\"}")]
    public async Task RejectsMalformedCallsBeforeIndexingAsync(string arguments)
    {
        var call = new FunctionCall(new("call"), ToolNames.LIBRARY_SEARCH, arguments);
        Assert.NotNull((await Open().RetrieveAsync(call, default)).Error);
        Assert.Empty(_root.GetFileSystemInfos());
    }

    [Fact]
    public void SearchRequiresExplicitChatOptIn()
    {
        var chat = AgentTask.ForChat("find", [], null);
        Assert.DoesNotContain(ToolNames.LIBRARY_SEARCH, chat.Tools);
        Assert.Contains(ToolNames.LIBRARY_SEARCH, chat.WithLibrarySearch().Tools);
        Assert.Throws<InvalidOperationException>(() => new AgentTask("cli", false, null).WithLibrarySearch());
    }

    [Fact]
    public async Task NavigationChecksReferenceAndOriginalDigestAsync()
    {
        Add("notes.md", "Needle " + new string('a', 920) + "\n\nSee the next section for exclusions.");
        var tools = Open();
        var read = new FunctionCall(new("read"), ToolNames.LIBRARY_READ, """{"reference":"L1"}""");
        Assert.NotNull((await tools.RetrieveAsync(read, default)).Error);
        var search = await tools.RetrieveAsync(Search("Needle"), default);
        Assert.Contains("L1", search.Output);
        Assert.DoesNotContain("exclusions", search.Output);
        var neighbors = await tools.RetrieveAsync(read, default);
        Assert.Contains("exclusions", neighbors.Output);
        Assert.Contains("L2", neighbors.Output);
        Add("notes.md", "Changed");
        var changed = new FunctionCall(new("next"), ToolNames.LIBRARY_READ, """{"reference":"L2"}""");
        Assert.Contains("unavailable", (await tools.RetrieveAsync(changed, default)).Error);
        Assert.Equal(2, tools.Passages.Length);
    }

    [Theory]
    [InlineData("Reimbursement", "Refund")]
    [InlineData("компенсация", "Возмещение")]
    public async Task ExpandedSearchKeepsOriginalFirstAsync(string query, string alternative)
    {
        Add("a.txt", alternative);
        Add("b.txt", query);
        var tools = Open();
        Assert.Null((await tools.RetrieveAsync(Search(query), default)).Error);
        Assert.Equal([query, alternative], tools.Passages.Select(item => item.Text));
        Assert.NotNull((await tools.RetrieveAsync(Search("***"), default)).Error);
        Assert.Empty(LibraryQuery.Alternatives("ABC123"));
    }

    [Fact]
    public async Task FollowsPhrasesAndNamesOnlyFromKnownHitsAsync()
    {
        Add("travel.md", "Flights: see International Allowances.");
        Add("policy.md", "International Allowances: consult exceptions.md.");
        Add("exceptions.md", "Exemption for delayed departures.");
        var tools = Open();
        await tools.RetrieveAsync(Search("flights"), default);
        Assert.NotNull((await tools.RetrieveAsync(Follow("L1", "exceptions.md"), default)).Error);
        Assert.NotNull((await tools.RetrieveAsync(Follow("L9", "Flights"), default)).Error);
        var first = await tools.RetrieveAsync(Follow("L1", "International Allowances"), default);
        Assert.Contains("L2", first.Output);
        Assert.DoesNotContain("travel.md", first.Output);
        var second = await tools.RetrieveAsync(Follow("L2", "exceptions.md"), default);
        Assert.Contains("delayed departures", second.Output);
        Assert.Equal("L1", tools.Parent("L2"));
        Assert.Equal("L2", tools.Parent("L3"));
    }

    private static FunctionCall Follow(string reference, string query) =>
        new(new("call"), ToolNames.LIBRARY_FOLLOW,
            System.Text.Json.JsonSerializer.Serialize(new { reference, query }));

    [Fact]
    public async Task VerifiesLiteralEvidenceAndReportsConflictingFieldsAsync()
    {
        Add("policy.txt", "Domestic\nDaily limit: 50 EUR");
        Add("amendment.txt", "Update\nDaily limit = 60 EUR");
        var tools = Open();
        await tools.RetrieveAsync(Search("Domestic"), default);
        Assert.Contains("matched", (await tools.RetrieveAsync(Verify("L1", "50 EUR"), default)).Output);
        Assert.Contains("unsupported", (await tools.RetrieveAsync(Verify("L1", "51 EUR"), default)).Output);
        Assert.Contains("unsupported", (await tools.RetrieveAsync(Verify("L9", "50 EUR"), default)).Output);
        await tools.RetrieveAsync(Search("Update"), default);
        var check = await tools.RetrieveAsync(Verify("L1", "Daily limit: 50 EUR"), default);
        Assert.Contains("conflict", check.Output);
        Assert.Contains("L2", check.Output);
    }

    private static FunctionCall Verify(string reference, string quote) =>
        new(new("call"), ToolNames.LIBRARY_VERIFY,
            System.Text.Json.JsonSerializer.Serialize(new { reference, quote }));

    [Fact]
    public async Task BudgetChargesAttemptsAndSuppressesNormalizedDuplicatesAsync()
    {
        Add("notes.md", "Refund amount");
        var tools = Open();
        Assert.Null((await tools.RetrieveAsync(Search("Refund amount"), default)).Error);
        int cost = tools.Budget.Tokens;
        Assert.True(cost > 0);
        Assert.Contains("Already", (await tools.RetrieveAsync(Search("REFUND   amount"), default)).Error);
        Assert.Equal(cost, tools.Budget.Tokens);
        for (int i = 2; i < RetrievalBudget.MAX_ATTEMPTS; i++)
        {
            Assert.NotNull((await tools.RetrieveAsync(Search(" "), default)).Error);
        }
        Assert.Contains("exhausted", (await tools.RetrieveAsync(Search("other"), default)).Error);
        Assert.Null((await Open().RetrieveAsync(Search("Refund amount"), default)).Error);
    }

    [Fact]
    public async Task OversizedNavigationCannotIntroduceUnseenReferencesAsync()
    {
        Add("guide.md", "Needle " + new string('a', 920) + "\n\nHidden next passage.");
        var index = new LibraryIndex(new LibraryEntry("Guides", [], null)
        {
            Folder = _root.FullName,
            Indexed = true
        }, Path.Combine(_root.FullName, "cache"));
        var result = await index.SearchAsync("Needle", AgentHost.StandaloneAttachments, null, null, null, default);
        var tools = Open(60);
        tools.Seed(result.Matches);
        var call = new FunctionCall(new("read"), ToolNames.LIBRARY_READ, """{"reference":"L1"}""");
        Assert.Contains("remaining", (await tools.RetrieveAsync(call, default)).Error);
        Assert.Single(tools.Passages);
        Assert.Null(tools.Parent("L2"));
        Assert.Equal(0, tools.Budget.Tokens);
    }

    [Fact]
    public async Task AnswerChecksEveryCitationAgainstItsOwnPassageAsync()
    {
        Add("one.txt", "Domestic\nCap: 50 EUR");
        Add("two.txt", "Abroad\nCap: 70 EUR");
        var tools = Open();
        await tools.RetrieveAsync(Search("Domestic"), default);
        await tools.RetrieveAsync(Search("Abroad"), default);
        const string answer = """
            "Domestic" [L1] “Abroad” [L1] «50 EUR» [L1] [L2] [L90] "Abroad" [L2]
            """;
        var checks = LibraryCitation.Inspect(answer, tools.Passages);
        Assert.Equal(["matched", "unsupported", "conflict", "unquoted", "unsupported", "matched"],
            checks.Select(check => check.Verdict.Status));
        Assert.Contains("L2", checks[2].Summary);
        Assert.Empty(LibraryCitation.Inspect("No citations [1].", tools.Passages));
        Assert.True(AgentTask.ForChat("find", [], null).WithLibrarySearch().WithRemainingTurns(1).UsesIndexedLibrary);
    }

    [Fact]
    public async Task ReportDistinguishesCitedAndRetrievedSourcesAsync()
    {
        Add("guide.md", "Flights: consult exceptions.md.");
        Add("exceptions.md", "Delayed departures");
        var tools = Open();
        var search = await tools.RetrieveAsync(Search("Flights"), default);
        var follow = await tools.RetrieveAsync(Follow("L1", "exceptions.md"), default);
        var citations = LibraryCitation.Inspect("\"Unknown\" [L2]", tools.Passages);
        var report = LibraryReport.Create(tools, [search, follow], citations);
        Assert.True(report.NeedsReview);
        Assert.Contains("unsupported", report.Summary);
        Assert.Contains("2/8", report.Usage);
        Assert.Contains("Flights", report.Steps[0]);
        Assert.Contains("L1 · retrieved", report.Labels[0]);
        Assert.Contains("L2 via L1 · cited", report.Labels[1]);
    }

    private LibraryRetrieval Open(int? window = null) => new(new LibraryIndex(
        new LibraryEntry("Guides", [], null) { Folder = _root.FullName, Indexed = true },
        Path.Combine(_root.FullName, "cache")), AgentHost.StandaloneAttachments, null, window, null);

    private static FunctionCall Search(string query) => new(new("call"), ToolNames.LIBRARY_SEARCH,
        System.Text.Json.JsonSerializer.Serialize(new { query }));

    private void Add(string name, string body) => File.WriteAllText(Path.Combine(_root.FullName, name), body);

    public void Dispose() => _root.Delete(true);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
}
