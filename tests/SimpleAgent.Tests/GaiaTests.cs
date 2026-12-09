using System.Net;
using SimpleAgent.Evaluation;
using SimpleAgent.Hosting;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class GaiaTests
{
    [Fact]
    public void DefaultsSelectOnlyTwoTasksAndIdSelectionPreservesManifestOrder()
    {
        GaiaEvaluation.DatasetRow[] rows = [new("a", "One?", null, null), new("b", "Two?", null, "2"),
            new("c", "Three?", null, "3")];
        var defaults = Command.Parse(["eval", "gaia", "--dataset", "test.jsonl"]).Evaluation!;
        Assert.Equal(["a", "b"], GaiaEvaluation.Select(rows, defaults).Select(row => row.Id));
        var selected = GaiaOptions.Parse(["--dataset", "test.jsonl", "--id", "c", "--id", "a", "--no-web"]);
        Assert.False(selected.Web);
        Assert.Equal(["a", "c"], GaiaEvaluation.Select(rows, selected).Select(row => row.Id));
        Assert.Throws<InvalidDataException>(() => GaiaEvaluation.Select([rows[0], rows[0]], defaults));
        Assert.Throws<ArgumentException>(() => GaiaEvaluation.Select([rows[0]], selected));
    }

    [Theory]
    [InlineData("--limit", "0")]
    [InlineData("--max-requests", "-1")]
    [InlineData("--id", "--no-web")]
    [InlineData("--other", "value")]
    public void InvalidBatchOptionsFailBeforeModelUse(string option, string value) =>
        Assert.Throws<ArgumentException>(() => GaiaOptions.Parse(["--dataset", "tasks.jsonl", option, value]));

    [Fact]
    public async Task BudgetCountsAttemptsAcrossTasksBeforeTransportAsync()
    {
        var transport = new CountingHandler();
        using var http = new HttpClient(new EvaluationBudget(1, transport));
        using var first = await http.GetAsync("https://example.org/");
        await Assert.ThrowsAsync<InvalidOperationException>(() => http.GetAsync("https://example.org/"));
        Assert.Equal(1, transport.Calls);
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }

        public int Calls { get; private set; }
    }
}
