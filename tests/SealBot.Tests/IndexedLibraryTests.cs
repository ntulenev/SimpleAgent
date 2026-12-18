using System.IO;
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

    private string Write(string name, string text)
    {
        string path = Path.Combine(_root.FullName, name);
        File.WriteAllText(path, text);
        return path;
    }

    public void Dispose() => _root.Delete(true);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
}
