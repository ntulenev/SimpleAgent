using System.IO;
using SimpleAgent.Models.Documents;
using Xunit;

namespace SealBot.Tests;

public sealed class IndexedLibraryTests : IDisposable
{
    [Fact]
    public void DiscoveryIncludesNestedDocumentsAndRejectsUnsupportedSelections()
    {
        var path = Write("sample.md", "Knowledge");
        var nested = Directory.CreateDirectory(Path.Combine(_root.FullName, "nested"));
        File.WriteAllText(Path.Combine(nested.FullName, "sample.md"), "Other");
        var image = Write("image.png", "ignored");
        var files = LibraryFiles.Discover([path], _root.FullName, default);
        Assert.Equal(2, files.Length);
        Assert.Contains(path, files);
        Assert.Throws<ArgumentException>(() => LibraryFiles.Discover([image], null, default));
        Assert.Throws<OperationCanceledException>(() =>
            LibraryFiles.Discover([], _root.FullName, new CancellationToken(true)));
    }

    [Fact]
    public void ChunksPreserveParagraphsOffsetsAndUnicode()
    {
        var first = new string('a', 500) + "\n\n";
        var body = first + new string('b', 959) + "🚂" + new string('c', 200);
        var file = Attachment.FromUtf8("sample.md", System.Text.Encoding.UTF8.GetBytes(body));
        var chunks = KnowledgeBase.Split(file, default).ToArray();
        Assert.Equal(first, chunks[0].Text);
        Assert.EndsWith("offset 502", chunks[1].Location);
        Assert.Equal(body, string.Concat(chunks.Select(chunk => chunk.Text)));
        Assert.All(chunks, chunk => Assert.False(char.IsHighSurrogate(chunk.Text[^1])));
        Assert.Throws<OperationCanceledException>(() =>
            KnowledgeBase.Split(file, new CancellationToken(true)).ToArray());
    }

    private string Write(string name, string text)
    {
        string path = Path.Combine(_root.FullName, name);
        File.WriteAllText(path, text);
        return path;
    }

    public void Dispose() => _root.Delete(true);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
}
