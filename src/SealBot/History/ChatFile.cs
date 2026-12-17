using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;

namespace SealBot;

/// <summary>Exact input bytes decoded by the attachment loader, without the original path.</summary>
internal sealed class ChatFile
{
    internal ChatFile(string name, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name != Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || name is "." or ".." || bytes.Length > MAX_BYTES)
        {
            throw new InvalidDataException("Invalid attachment name or size.");
        }
        Name = name;
        _bytes = [.. bytes];
        Digest = Convert.ToHexString(SHA256.HashData(bytes));
    }

    internal static async Task<ImmutableArray<ChatFile>> CaptureAsync(IReadOnlyList<string> paths,
        CancellationToken token)
    {
        var result = ImmutableArray.CreateBuilder<ChatFile>();
        int available = MAX_BYTES;
        foreach (string path in paths)
        {
            token.ThrowIfCancellationRequested();
            using var input = File.OpenRead(path);
            if (input.Length > available)
            {
                return [];
            }
            byte[] data = new byte[input.Length];
            await input.ReadExactlyAsync(data, token);
            available -= data.Length;
            result.Add(new ChatFile(Path.GetFileName(path), data));
        }
        return result.ToImmutable();
    }

    internal async Task<Attachment> DecodeAsync(IAttachmentLoader loader, CancellationToken token)
    {
        using var stream = new MemoryStream(_bytes.ToArray(), writable: false);
        return await loader.ReadAsync(stream, Name, true, token);
    }

    internal byte[] CopyBytes() => _bytes.ToArray();

    internal string Name { get; }
    internal string Digest { get; }
    internal int Length => _bytes.Length;
    internal const int MAX_BYTES = 32 * 1024 * 1024;
    private readonly ImmutableArray<byte> _bytes;
}
