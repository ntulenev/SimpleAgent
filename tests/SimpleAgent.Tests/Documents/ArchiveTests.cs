using System.IO.Compression;
using SimpleAgent.Models.Documents;
using SimpleAgent.Tools;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Documents")]
public sealed class ArchiveTests(ReaderFixture readers) : IClassFixture<ReaderFixture>
{
    [Theory]
    [InlineData("../sales.csv")]
    [InlineData("folder/../sales.csv")]
    [InlineData("/sales.csv")]
    [InlineData("C:/sales.csv")]
    [InlineData("folder\\sales.csv")]
    [InlineData("folder//sales.csv")]
    [InlineData("bad\nname.csv")]
    public async Task RejectsInvalidMemberNamesBeforeAnyToolCallAsync(string path)
    {
        using var stream = Pack((path, new byte[1]));
        await Assert.ThrowsAsync<InvalidDataException>(() => ArchiveReader.LoadAsync(stream, "input.zip", default));
    }

    [Fact]
    public async Task BoundsDirectoryAndTotalExpandedSizeBeforeOpeningAsync()
    {
        using var many = Pack(Enumerable.Range(0, ArchiveBundle.MAX_ENTRIES + 1)
            .Select(i => ($"{i}.txt", Array.Empty<byte>())).ToArray());
        using var duplicate = Pack(("note.txt", []), ("note.txt", []));
        using var oversized = Pack(("one.csv", new byte[ArchiveBundle.MAX_EXPANDED_BYTES]), ("two.txt", [0]));
        foreach (var stream in new[] { many, duplicate, oversized })
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => ArchiveReader.LoadAsync(stream, "input.zip", default));
        }
    }

    [Fact]
    public async Task DecodesOnlySelectedMembersAndAppliesExistingReaderLimitsAsync()
    {
        using var stream = Pack(("files/", []), ("files/note.md", "Use the final report."u8.ToArray()),
            ("invalid.xlsx", [0]), ("nested.zip", []), ("long.txt", new byte[Attachment.MAX_BYTES + 1]));
        var attachment = await ArchiveReader.LoadAsync(stream, "input.zip", default);
        var archive = Assert.IsType<ArchiveBundle>(attachment.Archive);
        var reader = readers.Archives;
        Assert.Equal(4, archive.Members.Length);
        Assert.Throws<FormatException>(() => archive.Find("files/NOTE.md"));
        Assert.Equal("Use the final report.", (await reader.OpenAsync(archive, archive.Find("files/note.md"),
            default)).Content);
        foreach (var name in new[] { "invalid.xlsx", "nested.zip", "long.txt" })
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => reader.OpenAsync(archive,
                archive.Find(name), default));
        }
    }

    private static MemoryStream Pack(params (string Path, byte[] Bytes)[] files)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, bytes) in files)
            {
                using var output = zip.CreateEntry(path).Open();
                output.Write(bytes);
            }
        }

        stream.Position = 0;
        return stream;
    }
}
