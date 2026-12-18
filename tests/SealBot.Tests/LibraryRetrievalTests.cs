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

    private LibraryRetrieval Open() => new(new LibraryIndex(
        new LibraryEntry("Guides", [], null) { Folder = _root.FullName, Indexed = true },
        Path.Combine(_root.FullName, "cache")), AgentHost.StandaloneAttachments, null, null, null);

    private static FunctionCall Search(string query) => new(new("call"), ToolNames.LIBRARY_SEARCH,
        System.Text.Json.JsonSerializer.Serialize(new { query }));

    private void Add(string name, string body) => File.WriteAllText(Path.Combine(_root.FullName, name), body);

    public void Dispose() => _root.Delete(true);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
}
