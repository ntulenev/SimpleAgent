using System.IO;
using Microsoft.Data.Sqlite;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Documents;
using Xunit;

namespace SealBot.Tests;

public sealed class WorkspaceTests : IDisposable
{
    [Fact]
    public void ReopensEvidenceOnlyForTheOriginalOwnerAndBranches()
    {
        var header = Archive.Append(Owner, null, Sample());
        var saved = Archive.Read(Owner, header);
        var evidence = Assert.Single(saved.Turns).Evidence;
        Assert.NotNull(evidence);
        Assert.Equal("private excerpt", Assert.Single(evidence.Passages).Text);
        Assert.DoesNotContain("private excerpt", saved.Context());
        var branch = Archive.Append(Owner, null, new ChatExchange("Next", "OK", [], "m"), new ChatOrigin(header, 1));
        Assert.NotNull(Archive.Read(Owner, branch).Turns[0].Evidence);
        var copy = Archive.Copy(Owner, Other, header);
        Assert.Null(Assert.Single(Archive.Read(Other, copy).Turns).Evidence);
        Archive.Delete(Owner, header);
        Assert.Equal(1L, Scalar("SELECT count(*) FROM evidence"));
    }

    [Fact]
    public void CorruptEvidenceLeavesTheTranscriptReadable()
    {
        var header = Archive.Append(Owner, null, Sample());
        Scalar("UPDATE evidence SET payload='{}'; SELECT 1");
        var turn = Assert.Single(Archive.Read(Owner, header).Turns);
        Assert.Null(turn.Evidence);
        Assert.True(turn.EvidenceUnavailable);
        Assert.Equal("Answer", turn.Answer);
    }

    private static ChatExchange Sample() => new("Question", "Answer", [], "m")
    {
        Evidence = new ChatEvidence([new KnowledgePassage("guide.md", "Text", "private excerpt")],
            new LibraryReport("Usage", ["Search"], ["L1"], []))
    };

    private long Scalar(string query)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_root.FullName, "history-v1.sqlite"),
            Pooling = false
        }.ConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = query;
        return (long)command.ExecuteScalar()!;
    }

    public void Dispose() => _root.Delete(true);

    private IChatArchive Archive => ChatArchive.Open(_root.FullName);
    private static ProviderIdentity Owner => new("https://example.test/", "m");
    private static ProviderIdentity Other => new("https://other.test/", "m");
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
}
