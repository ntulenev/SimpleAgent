using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using Xunit;

namespace SimpleAgent.Tests;

internal sealed class TaskStreamLoader : IAttachmentLoader
{
    public Task<Attachment> LoadAsync(string path, CancellationToken token) =>
        throw new InvalidOperationException("The verified document must not be reopened.");

    public async Task<Attachment> ReadAsync(Stream stream, string name, bool local, CancellationToken token)
    {
        Assert.True(local);
        Assert.False(stream.CanWrite);
        Assert.Equal("approved.txt", name);
        Reads++;
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, token);
        return Attachment.FromUtf8(name, buffer.ToArray());
    }

    internal int Reads { get; private set; }
}
